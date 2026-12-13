using System.Text.RegularExpressions;

namespace SGS.DocumentProcessing.Services.Extraction.Tables;

/// <summary>
/// Replace only a unique run of complete native text lines. Region text comes
/// from iText at the Tabula bounds, not from a search for arbitrary cell values.
/// The cell inventory independently checks that no native characters disappear.
/// </summary>
internal static class NativeTableSpanMatcher
{
    private static readonly Regex Lines = new(@"[^\n]+", RegexOptions.Compiled);

    public static (int Start, int Length)? Find(string pageText, string regionText, CellResult[][] rows)
    {
        string region = WithoutWhitespace(regionText);
        if (region.Length == 0 || !SameInventory(regionText, rows))
        {
            return null;
        }

        var lines = Lines.Matches(pageText).Cast<Match>()
            .Select(m => (Match: m, Key: WithoutWhitespace(m.Value)))
            .Where(l => l.Key.Length != 0).ToArray();
        (int Start, int Length)? found = null;
        for (int i = 0; i < lines.Length; i++)
        {
            int consumed = 0;
            for (int j = i; j < lines.Length; j++)
            {
                string key = lines[j].Key;
                if (key.Length > region.Length - consumed ||
                    !region.AsSpan(consumed, key.Length).SequenceEqual(key.AsSpan()))
                {
                    break;
                }

                consumed += key.Length;
                if (consumed != region.Length)
                {
                    continue;
                }

                if (found is not null)
                {
                    return null; // same text occurs elsewhere on the page
                }

                int start = lines[i].Match.Index;
                found = (start, lines[j].Match.Index + lines[j].Match.Length - start);
                break;
            }
        }
        return found;
    }

    private static bool SameInventory(string nativeText, CellResult[][] rows)
    {
        // Explicit typographical equivalences observed in the two PDF readers.
        // Preserve the actual reconstructed cell strings and original native text.
        static string Key(string s) => WithoutWhitespace(s.Replace("…", "...", StringComparison.Ordinal)
            .Replace("№", "No", StringComparison.Ordinal));
        string cells = string.Concat(rows.SelectMany(r => r).Select(c => c.Text));
        return Key(nativeText).OrderBy(c => c).SequenceEqual(Key(cells).OrderBy(c => c));
    }

    private static string WithoutWhitespace(string value) => new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
