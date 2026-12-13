using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Associates adjacent native table parts without changing canonical source text or offsets.</summary>
public static partial class TableContinuationResolver
{
    private const double HorizontalTolerance = 2.0;

    private sealed record TablePart(DocumentSource Source, PdfTableRegion Region, string[][] Rows);

    public static IReadOnlyDictionary<string, string> Resolve(IReadOnlyList<DocumentBlock> blocks,
        IReadOnlyDictionary<string, DocumentSource> sources)
    {
        var continuations = new Dictionary<string, string>(StringComparer.Ordinal);
        TablePart? previous = null;
        string? previousSection = null;
        foreach (var block in blocks)
        {
            var current = GetTablePart(block, sources);
            if (previous is not null && current is not null &&
                string.Equals(previousSection, block.SectionPath, StringComparison.Ordinal) &&
                IsContinuation(previous, current))
            {
                string root = continuations.GetValueOrDefault(previous.Source.SourceId, previous.Source.SourceId);
                continuations[current.Source.SourceId] = root;
            }

            previous = current;
            previousSection = block.SectionPath;
        }

        return continuations;
    }

    private static TablePart? GetTablePart(DocumentBlock block, IReadOnlyDictionary<string, DocumentSource> sources)
    {
        if (block.Kind != DocumentContentKind.Table || !sources.TryGetValue(block.SourceId, out var source) ||
            source.TableRegion is not { } region || source.Status != SourceExtractionStatus.Extracted ||
            block.StartOffset != 0 || block.Text != source.Text)
        {
            return null;
        }

        string[] lines = block.Text.Split('\n');
        if (lines.Length != region.RowCount + 1 || region.RowCount < 2 || region.ColumnCount < 2)
        {
            return null;
        }

        var rows = new List<string[]>();
        foreach (string line in lines.Skip(1))
        {
            var cells = ReadCells(line);
            if (cells.Length != region.ColumnCount)
            {
                return null;
            }

            rows.Add(cells);
        }

        return new TablePart(source, region, rows.ToArray());
    }

    private static bool IsContinuation(TablePart previous, TablePart current)
    {
        if (previous.Source.PageNumber is not int previousPage || current.Source.PageNumber != previousPage + 1 ||
            previous.Region.ColumnCount != current.Region.ColumnCount ||
            Math.Abs(previous.Region.Left - current.Region.Left) > HorizontalTolerance ||
            Math.Abs(previous.Region.Right - current.Region.Right) > HorizontalTolerance)
        {
            return false;
        }

        // Matching geometry alone is not enough: require explicit row continuity.
        return HasSequentialIdentifiers(previous.Rows, current.Rows) ||
            HasSplitKeyValueRow(previous.Rows, current.Rows);
    }

    private static bool HasSequentialIdentifiers(string[][] previous, string[][] current)
    {
        return AreConsecutive(previous[^2][0], previous[^1][0]) &&
            AreConsecutive(previous[^1][0], current[0][0]) &&
            AreConsecutive(current[0][0], current[1][0]);
    }

    private static bool AreConsecutive(string first, string second)
    {
        var left = RowIdentifier().Match(first.Trim());
        var right = RowIdentifier().Match(second.Trim());
        return left.Success && right.Success &&
            left.Groups["prefix"].Value == right.Groups["prefix"].Value &&
            left.Groups["suffix"].Value == right.Groups["suffix"].Value &&
            int.TryParse(left.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int before) &&
            int.TryParse(right.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int after) &&
            (long)before + 1 == after;
    }

    private static bool HasSplitKeyValueRow(string[][] previous, string[][] current)
    {
        // A two-column key/value table can continue its final value on the next page.
        return previous[^1].Length == 2 && !string.IsNullOrWhiteSpace(previous[^1][0]) &&
            !string.IsNullOrWhiteSpace(previous[^1][1]) && string.IsNullOrWhiteSpace(current[0][0]) &&
            !string.IsNullOrWhiteSpace(current[0][1]) && !string.IsNullOrWhiteSpace(current[1][0]);
    }

    private static string[] ReadCells(string row)
    {
        if (row.Length < 2 || row[0] != '|' || row[^1] != '|')
        {
            return [];
        }

        var cells = new List<string>();
        var cell = new StringBuilder();
        bool escaped = false;
        foreach (char character in row.AsSpan(1))
        {
            if (escaped)
            {
                cell.Append(character);
                escaped = false;
                continue;
            }

            if (character == '\\')
            {
                cell.Append(character);
                escaped = true;
            }
            else if (character == '|')
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(character);
            }
        }

        return escaped || cell.Length != 0 ? [] : cells.ToArray();
    }

    [GeneratedRegex(@"^(?<prefix>[A-Za-z]*)(?<number>[0-9]+)(?<suffix>\.?)$")]
    private static partial Regex RowIdentifier();
}
