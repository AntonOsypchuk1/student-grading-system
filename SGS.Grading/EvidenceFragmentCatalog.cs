using System.Globalization;
using System.Text.RegularExpressions;

namespace SGS.Grading;

public sealed record EvidenceFragment(string Id, string Text, int StartOffset);

// IDs are local to the exact grading context, not persistent document or database IDs.
public static class EvidenceFragmentCatalog
{
    private const int PreferredFragmentLength = 320;

    public static IReadOnlyList<EvidenceFragment> Create(string document)
    {
        var fragments = new List<EvidenceFragment>();
        int start = -1;
        int end = 0;

        foreach (Match line in Regex.Matches(document, @"[^\r\n]+"))
        {
            if (string.IsNullOrWhiteSpace(line.Value))
            {
                continue;
            }

            int lineEnd = line.Index + line.Length;
            if (start >= 0)
            {
                string gap = document[end..line.Index];
                bool sameParagraph = gap is "\n" or "\r\n" or "\r";
                if (!sameParagraph || lineEnd - start > PreferredFragmentLength)
                {
                    AddFragment();
                    start = -1;
                }
            }

            if (start < 0)
            {
                start = line.Index;
            }

            end = lineEnd;
        }

        if (start >= 0)
        {
            AddFragment();
        }

        return fragments;

        void AddFragment()
        {
            // Keep source characters and line endings. Long individual lines are never truncated.
            string id = "E" + (fragments.Count + 1).ToString("D4", CultureInfo.InvariantCulture);
            fragments.Add(new(id, document[start..end], start));
        }
    }
}
