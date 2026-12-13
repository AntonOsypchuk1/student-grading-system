using SemanticAnalysis.Service.Evaluation.Models;
using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Verification;

internal sealed record VerificationContext(bool IsCompact, string Reason, IReadOnlyDictionary<string, string> Fragments);

// Citation-seeded local verification: a bounded optimization, not a substitute for global evidence search.
internal static class VerificationContextSelector
{
    public static VerificationContext Select(AtomicEvidenceBatch batch, AtomicScoreResult auditScore,
        IReadOnlyList<AtomicRubricCriterion> criteria, IReadOnlySet<string> selectedIds, bool compactRequested)
    {
        var fragments = batch.Fragments.OrderBy(f => f.StartOffset).ToArray();
        VerificationContext Full(string reason) => new(false, reason,
            batch.Fragments.ToDictionary(f => f.Id, f => f.Text, StringComparer.Ordinal));
        if (!compactRequested)
        {
            return Full("full_requested");
        }

        var selected = auditScore.Criteria.SelectMany(c => c.Items).Where(i => selectedIds.Contains(i.Item.Id)).ToArray();
        // Unresolved/negative judgments and checks requiring global or distinct observations need the whole document.
        if (selected.Any(i => i.Item.Critical || i.Item.DistinctEvidenceGroup is not null || i.Item.DeterministicCheck is not null))
        {
            return Full("critical_or_global_requirement");
        }

        if (selected.Any(i => i.State != AtomicEvidenceState.Supported || i.Issue is not null || i.Judgment.EvidenceIds.Count == 0))
        {
            return Full("missing_or_conflicting_evidence");
        }

        var relatedIds = criteria.SelectMany(c => c.Items).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var seeds = batch.Judgments.Where(j => relatedIds.Contains(j.ItemId)).SelectMany(j => j.EvidenceIds)
            .ToHashSet(StringComparer.Ordinal);
        var keep = new HashSet<int>();
        for (int i = 0; i < fragments.Length; i++)
        {
            if (!seeds.Contains(fragments[i].Id))
            {
                continue;
            }

            // Preserve neighboring observations and the nearest preceding physical-page marker.
            for (int j = Math.Max(0, i - 1); j <= Math.Min(fragments.Length - 1, i + 1); j++)
            {
                keep.Add(j);
            }
        }
        ExpandStructuredGroups(fragments, keep);

        foreach (int i in keep.ToArray())
        {
            for (int j = i; j >= 0; j--)
            {
                if (fragments[j].Text.StartsWith("[PDF page ", StringComparison.Ordinal))
                {
                    keep.Add(j);
                    break;
                }
            }
        }

        if (keep.Count == 0 || keep.Count == fragments.Length)
        {
            return Full("no_context_reduction");
        }

        return new(true, "citation_neighborhood", fragments.Where((_, i) => keep.Contains(i))
            .ToDictionary(f => f.Id, f => f.Text, StringComparer.Ordinal));
    }

    private static void ExpandStructuredGroups(IReadOnlyList<EvidenceFragment> fragments, HashSet<int> keep)
    {
        var groups = keep.Select(index => fragments[index].GroupStartOffset).OfType<int>().ToHashSet();
        if (groups.Count == 0)
        {
            return;
        }

        // Restore the header/marker and every row or visual observation in a selected block.
        // Keep adjacent plain text (e.g. the caption), but do not recursively add unrelated groups.
        for (int i = 0; i < fragments.Count; i++)
        {
            if (fragments[i].GroupStartOffset is not int group || !groups.Contains(group))
            {
                continue;
            }

            keep.Add(i);
            if (i > 0 && fragments[i - 1].GroupStartOffset is null)
            {
                keep.Add(i - 1);
            }

            if (i + 1 < fragments.Count && fragments[i + 1].GroupStartOffset is null)
            {
                keep.Add(i + 1);
            }
        }
    }
}
