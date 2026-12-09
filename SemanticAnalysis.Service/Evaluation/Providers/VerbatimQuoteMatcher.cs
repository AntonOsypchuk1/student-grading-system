using System.Text;

namespace SemanticAnalysis.Service.Evaluation.Providers;

// Accept contiguous source text with limited PDF layout normalization.
// Always return the original, unmodified substring of the supplied document.
internal sealed class VerbatimQuoteMatcher(string document)
{
    private (string Text, List<(int Start, int End)> Offsets)? normalizedDocument;
    private (string Text, List<(int Start, int End)> Offsets)? dehyphenatedDocument;

    public bool TryMatch(string quote, out string verbatim)
    {
        verbatim = "";
        if (string.IsNullOrWhiteSpace(quote))
            return false;
        if (document.Contains(quote, StringComparison.Ordinal))
        {
            verbatim = quote;
            return true;
        }

        var normalizedQuote = Normalize(quote.Trim()).Text;
        normalizedDocument ??= Normalize(document);
        if (TryFind(normalizedDocument.Value, normalizedQuote, out verbatim))
            return true;

        dehyphenatedDocument ??= Normalize(document, removeDiscretionaryHyphens: true);
        return TryFind(dehyphenatedDocument.Value, normalizedQuote, out verbatim);
    }

    private bool TryFind((string Text, List<(int Start, int End)> Offsets) source,
        string quote, out string verbatim)
    {
        verbatim = "";
        if (quote.Length == 0)
            return false;

        var index = source.Text.IndexOf(quote, StringComparison.Ordinal);
        if (index < 0)
            return false;

        var start = source.Offsets[index].Start;
        var end = source.Offsets[index + quote.Length - 1].End;
        verbatim = document[start..end];
        return true;
    }

    private static (string Text, List<(int Start, int End)> Offsets) Normalize(string text,
        bool removeDiscretionaryHyphens = false)
    {
        var result = new StringBuilder(text.Length);
        var offsets = new List<(int Start, int End)>(text.Length);
        for (var index = 0; index < text.Length;)
        {
            if (removeDiscretionaryHyphens && TrySkipDiscretionaryHyphen(text, index, out var next))
            {
                index = next;
                continue;
            }

            var start = index++;
            if (char.IsWhiteSpace(text[start]))
            {
                while (index < text.Length && char.IsWhiteSpace(text[index]))
                    index++;
                result.Append(' ');
            }
            else
            {
                result.Append(text[start]);
            }
            offsets.Add((start, index));
        }
        return (result.ToString(), offsets);
    }

    private static bool TrySkipDiscretionaryHyphen(string text, int index, out int next)
    {
        next = index + 1;
        var hyphen = text[index];
        if (hyphen is not ('-' or '\u00AD') || index == 0 || !char.IsLetter(text[index - 1]))
            return false;

        var lineBreaks = 0;
        while (next < text.Length && text[next] is ' ' or '\t' or '\r' or '\n')
        {
            if (text[next] == '\n' || (text[next] == '\r' &&
                (next + 1 == text.Length || text[next + 1] != '\n')))
                lineBreaks++;
            next++;
        }

        if (next == text.Length || !char.IsLetter(text[next]) || lineBreaks > 2)
            return false;
        if (lineBreaks == 0 && next != index + 1)
            return false;

        // Soft hyphens are discretionary. Ordinary hyphens are ambiguous:
        // only join lowercase Cyrillic words across one or two line breaks.
        // Do not alter Latin commands, IP addresses or inline hyphenated words.
        return hyphen == '\u00AD' || (lineBreaks > 0 &&
            IsLowercaseCyrillic(text[index - 1]) && IsLowercaseCyrillic(text[next]));
    }

    private static bool IsLowercaseCyrillic(char value) =>
        value is >= '\u0400' and <= '\u052F' && char.IsLower(value);
}
