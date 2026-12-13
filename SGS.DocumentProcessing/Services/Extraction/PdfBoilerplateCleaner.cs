using System.Text.RegularExpressions;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Extraction;

/// <summary>
/// Removes recurring page furniture from indexing blocks without rewriting source text.
/// Source offsets continue to address the original, normalized extracted PDF text.
/// No text is removed from DocumentSource.Text.
/// </summary>
internal static class PdfBoilerplateCleaner
{
    private static readonly Regex Lines = new(@"[^\n]+", RegexOptions.Compiled);
    private static readonly Regex WhiteSpace = new(@"\s+", RegexOptions.Compiled);

    private sealed record Line(int Offset, string Text, string Key);

    public static (IReadOnlyList<DocumentSource> Sources, List<DocumentBlock> Blocks)
        Clean(IReadOnlyList<DocumentSource> sources, List<string> warnings,
            IReadOnlyList<DocumentSource>? tableSources = null)
    {
        var tablesByPage = (tableSources ?? []).ToLookup(t => t.TableRegion!.ParentSourceId);
        var pages = sources.Select(source => ReadNativeLines(source, tablesByPage[source.SourceId])).ToList();
        var recurrent = FindRecurringLines(pages, sources.Count);

        var retained = new List<DocumentBlock>();
        var processed = new List<DocumentSource>(sources.Count);
        string? section = null;
        for (int page = 0; page < sources.Count; page++)
        {
            var source = sources[page];
            var lines = pages[page];
            var ignored = FindIgnoredLineOffsets(lines, recurrent);
            var pageTables = tablesByPage[source.SourceId].ToArray();
            IgnoreReconstructedTableLines(source, pageTables, ignored);
            var tableStarts = pageTables.ToDictionary(t => t.TableRegion!.NativeStartOffset);
            ExtractionTextUtilities.AddPageBlocks(source.Text, source.SourceId,
                retained, ref section, ignored, tableStarts);

            bool usable = pageTables.Length > 0 || retained.Any(b => b.SourceId == source.SourceId);
            if (!usable && source.Status == SourceExtractionStatus.Extracted)
            {
                warnings.Add($"PDF page {source.PageNumber} has no usable text after removing repeated page furniture; image-based content may need manual review.");
            }

            processed.Add(source with
            {
                Status = usable ? SourceExtractionStatus.Extracted : SourceExtractionStatus.EmptyOrUnreadable
            });
        }
        processed.AddRange(tableSources ?? []);
        return (processed, retained);
    }

    private static List<Line> ReadNativeLines(DocumentSource source, IEnumerable<DocumentSource> tables)
    {
        return Lines.Matches(source.Text).Cast<Match>()
            .Select(match => new Line(match.Index, match.Value.Trim(), Key(match.Value)))
            .Where(line => line.Text.Length > 0 && !tables.Any(table => table.TableRegion!.ContainsOffset(line.Offset)))
            .ToList();
    }

    private static HashSet<string> FindRecurringLines(IReadOnlyList<List<Line>> pages, int pageCount)
    {
        // Repeated text must occur on different pages to qualify as document furniture.
        int threshold = Math.Max(3, (int)Math.Ceiling(pageCount * 0.5));
        return pages.SelectMany(lines => lines.Select(line => line.Key).Distinct())
            .GroupBy(key => key)
            .Where(group => group.Count() >= threshold && group.Key.Length >= 4)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<int> FindIgnoredLineOffsets(List<Line> lines, HashSet<string> recurrent)
    {
        var ignored = new HashSet<int>();
        if (lines.Count >= 8 && recurrent.Contains(lines[0].Key))
        {
            ignored.Add(lines[0].Offset);
        }

        int anchor = FindFooterStart(lines, recurrent);
        if (anchor >= 0)
        {
            for (int i = anchor; i < lines.Count; i++)
            {
                ignored.Add(lines[i].Offset);
            }
        }
        else
        {
            // Fallback: remove only high-confidence repeated tail lines.
            for (int i = Math.Max(1, (int)(lines.Count * 0.4)); i < lines.Count; i++)
            {
                if (recurrent.Contains(lines[i].Key))
                {
                    ignored.Add(lines[i].Offset);
                }
            }
        }

        return ignored;
    }

    private static void IgnoreReconstructedTableLines(DocumentSource source,
        IReadOnlyList<DocumentSource> tables, HashSet<int> ignored)
    {
        foreach (Match match in Lines.Matches(source.Text))
        {
            if (tables.Any(table => table.TableRegion!.ContainsOffset(match.Index)))
            {
                ignored.Add(match.Index);
            }
        }
    }

    private static int FindFooterStart(List<Line> lines, HashSet<string> recurrent)
    {
        if (lines.Count == 0)
        {
            return -1;
        }

        int earliest = lines.Count <= 12 ? 0 : (int)(lines.Count * 0.35);
        for (int i = earliest; i < lines.Count; i++)
        {
            if (!recurrent.Contains(lines[i].Key))
            {
                continue;
            }

            var tail = lines.Skip(i).ToArray();
            // A multi-line footer typically contains multiple recurrent markers
            // and short administrative labels. Do not delete long body paragraphs.
            int markers = tail.Count(line => recurrent.Contains(line.Key));
            if (markers < 2 || tail.Length > 24 || tail.Any(line => line.Text.Length > 120))
            {
                continue;
            }

            return i;
        }
        return -1;
    }

    private static string Key(string text) =>
        WhiteSpace.Replace(text.Trim(), " ").ToLowerInvariant();
}
