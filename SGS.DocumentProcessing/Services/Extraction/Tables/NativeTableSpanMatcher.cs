using System.Text.RegularExpressions;

namespace SGS.DocumentProcessing.Services.Extraction.Tables;

/// <summary>Matches a table to a unique run of complete native lines without dropping cell content.</summary>
internal static class NativeTableSpanMatcher
{
    private static readonly Regex Lines = new(@"[^\n]+", RegexOptions.Compiled);

    private sealed record NativeLine(int Start, int End, string Key);

    public static (int Start, int Length)? Find(string pageText, string regionText, CellResult[][] rows)
    {
        string region = WithoutWhitespace(regionText);
        if (region.Length == 0 || !SameInventory(regionText, rows))
        {
            return null;
        }

        var lines = Lines.Matches(pageText).Cast<Match>()
            .Select(match => new NativeLine(match.Index, match.Index + match.Length, WithoutWhitespace(match.Value)))
            .Where(line => line.Key.Length != 0).ToArray();

        (int Start, int Length)? found = null;
        for (int i = 0; i < lines.Length; i++)
        {
            int? end = FindMatchingEnd(lines, i, region);
            if (end is null)
            {
                continue;
            }

            if (found is not null)
            {
                return null; // Ambiguous match elsewhere on the page.
            }

            int start = lines[i].Start;
            found = (start, lines[end.Value].End - start);
        }

        return found;
    }

    private static int? FindMatchingEnd(IReadOnlyList<NativeLine> lines, int start, string region)
    {
        int consumed = 0;
        for (int i = start; i < lines.Count; i++)
        {
            string key = lines[i].Key;
            if (key.Length > region.Length - consumed ||
                !region.AsSpan(consumed, key.Length).SequenceEqual(key.AsSpan()))
            {
                return null;
            }

            consumed += key.Length;
            if (consumed == region.Length)
            {
                return i;
            }
        }

        return null;
    }

    private static bool SameInventory(string nativeText, CellResult[][] rows)
    {
        string cells = string.Concat(rows.SelectMany(row => row).Select(cell => cell.Text));
        return InventoryKey(nativeText).OrderBy(character => character)
            .SequenceEqual(InventoryKey(cells).OrderBy(character => character));
    }

    private static string InventoryKey(string text)
    {
        // Only explicit typographical differences between the readers are equivalent.
        return WithoutWhitespace(text.Replace("…", "...", StringComparison.Ordinal)
            .Replace("№", "No", StringComparison.Ordinal));
    }

    private static string WithoutWhitespace(string value) => new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
