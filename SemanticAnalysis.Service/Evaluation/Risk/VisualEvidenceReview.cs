using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Risk;

/// <summary>Uses source-group provenance, not a model's self-reported confidence or rubric keywords.</summary>
internal sealed class VisualEvidenceReview
{
    public const string ProvisionalReason = "visual_evidence_unverified";
    public const string UncertainReason = "visual_evidence_uncertain";
    public const string UnresolvedIssue = "visual_evidence_unresolved";

    private sealed record VisualCitation(bool Uncertain, bool RequiresAbstention);
    private readonly Dictionary<string, VisualCitation> _citations = new(StringComparer.Ordinal);

    public VisualEvidenceReview(IReadOnlyList<EvidenceFragment>? fragments)
    {
        if (fragments is null)
        {
            return;
        }

        foreach (var group in fragments.Where(f => f.GroupStartOffset.HasValue).GroupBy(f => f.GroupStartOffset))
        {
            var first = group.OrderBy(f => f.StartOffset).First();
            var citation = ReadGroup(first);
            if (citation is null)
            {
                continue;
            }

            foreach (var fragment in group)
            {
                _citations.Add(fragment.Id, citation);
            }
        }
    }

    public (string? Reason, bool OnlyUnresolvedVisual) Assess(IReadOnlyList<string> evidenceIds)
    {
        var citations = evidenceIds.Where(_citations.ContainsKey).Select(id => _citations[id]).ToArray();
        if (citations.Length == 0)
        {
            return (null, false);
        }

        string reason = citations.Any(c => c.Uncertain) ? UncertainReason : ProvisionalReason;
        bool onlyUnresolved = citations.Length == evidenceIds.Count && citations.All(c => c.RequiresAbstention);
        return (reason, onlyUnresolved);
    }

    private static VisualCitation? ReadGroup(EvidenceFragment first)
    {
        string[] lines = first.Text.Split('\n', 3);
        if (lines.Length < 2 || first.StartOffset != first.GroupStartOffset)
        {
            return null;
        }

        string marker = lines[0].TrimEnd('\r');
        bool visual = marker.StartsWith("[Visual ", StringComparison.Ordinal) || marker == "[Visual]";
        bool ocr = marker.StartsWith("[OCR ", StringComparison.Ordinal) || marker == "[OCR]";
        bool diagram = marker.StartsWith("[Diagram ", StringComparison.Ordinal) || marker == "[Diagram]";
        if (!visual && !ocr && !diagram)
        {
            return null;
        }

        return lines[1].TrimEnd('\r') switch
        {
            StructuredEvidenceFormat.VisualProvisional => new(false, false),
            StructuredEvidenceFormat.VisualLimited => new(true, false),
            StructuredEvidenceFormat.VisualUncertain or StructuredEvidenceFormat.VisualUnavailable => new(true, visual),
            // Legacy extraction snapshots have no status prefix; retain their prior behavior.
            _ => null
        };
    }
}
