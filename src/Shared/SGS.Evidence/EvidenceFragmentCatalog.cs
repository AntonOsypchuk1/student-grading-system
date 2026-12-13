using System.Globalization;
using System.Text.RegularExpressions;

namespace SGS.Evidence;

public sealed record EvidenceFragment(string Id, string Text, int StartOffset)
{
    // Local offset of the table or visual block marker; not sent as prompt metadata.
    public int? GroupStartOffset { get; init; }
}

// IDs are local to the exact grading context, not persistent document or database IDs.
public static partial class EvidenceFragmentCatalog
{
    private const int PreferredFragmentLength = 320;

    public static IReadOnlyList<EvidenceFragment> Create(string document)
    {
        var fragments = new List<EvidenceFragment>();
        var tracker = StructuredEvidenceFormat.IsStructured(document) ? new StructuredBlockTracker() : null;
        int start = -1;
        int end = 0;
        int? fragmentGroup = null;

        foreach (Match line in Lines().Matches(document))
        {
            if (string.IsNullOrWhiteSpace(line.Value) || (tracker is not null && line.Index == 0))
            {
                continue;
            }

            int lineEnd = line.Index + line.Length;
            bool adjacent = start >= 0 && (document[end..line.Index] is "\n" or "\r\n" or "\r");
            int? group = tracker?.GetGroup(line.Value, line.Index, adjacent);
            if (start >= 0 && (!adjacent || lineEnd - start > PreferredFragmentLength || group != fragmentGroup))
            {
                AddFragment();
                start = -1;
            }

            if (start < 0)
            {
                start = line.Index;
                fragmentGroup = group;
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
            // Keep exact source characters. Long rows and other individual lines are never truncated.
            string id = "E" + (fragments.Count + 1).ToString("D4", CultureInfo.InvariantCulture);
            fragments.Add(new EvidenceFragment(id, document[start..end], start)
            {
                GroupStartOffset = fragmentGroup
            });
        }
    }

    [GeneratedRegex(@"[^\r\n]+")]
    private static partial Regex Lines();
}
