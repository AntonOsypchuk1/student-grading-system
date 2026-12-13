using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification.Checks;

namespace SemanticAnalysis.Service.Evaluation.Verification;

public sealed class AdaptiveVerificationPolicy
{
    public const int MaxUnits = 4;

    public IReadOnlyList<VerificationSelection> Select(CreditRiskAssessment risk, int maxUnits = MaxUnits)
    {
        ArgumentNullException.ThrowIfNull(risk);
        if (maxUnits is < 0 or > MaxUnits)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUnits));
        }

        var ranked = risk.Items.Where(i => i.Uncertainty > 0 &&
                                           !i.Factors.Contains(VisualEvidenceReview.UnresolvedIssue) &&
                                           !i.Factors.Any(f => f.StartsWith(RouterOsForwardOrderCheck.IssuePrefix, StringComparison.Ordinal)))
            .OrderByDescending(i => i.Priority)
            .ThenByDescending(i => i.Critical)
            .ThenBy(i => i.ItemId, StringComparer.Ordinal)
            .ToArray();
        var selected = new List<VerificationSelection>();
        var selectedIds = new HashSet<string>(StringComparer.Ordinal);

        void Add(AtomicItemRisk item, string reason)
        {
            selected.Add(new VerificationSelection(item.ItemId, item.Priority, reason));
            selectedIds.Add(item.ItemId);
        }

        // A conflict group is a coupled decision. Reserve its whole group when it fits;
        // otherwise never pretend a partial group recheck proves distinctness.
        var groups = ranked.Where(i => i.DistinctEvidenceGroup is not null)
            .GroupBy(i => i.DistinctEvidenceGroup)
            .Where(g => g.Any(i => i.Factors.Contains("shared_distinct_evidence")))
            .OrderByDescending(g => g.Sum(i => i.Priority)).ThenBy(g => g.Key, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group.Count() != risk.Items.Count(i => i.DistinctEvidenceGroup == group.Key) ||
                group.Count() > maxUnits - selected.Count)
            {
                continue;
            }

            foreach (var item in group.OrderBy(i => i.ItemId, StringComparer.Ordinal))
            {
                Add(item, "distinct_group_repair");
            }
        }

        // Hard critical uncertainty precedes remaining ordinary units.
        foreach (var item in ranked.Where(i => i.Critical && i.Uncertainty == 1 && !selectedIds.Contains(i.ItemId))
                     .Take(maxUnits - selected.Count))
        {
            Add(item, "critical_conflict");
        }

        int remaining = maxUnits - selected.Count;
        var ordinary = ranked.Where(i => !selectedIds.Contains(i.ItemId)).ToArray();
        bool reserveAudit = maxUnits > 1 && remaining > 0 &&
                            ordinary.Any(i => i.State == AtomicEvidenceState.Supported);
        foreach (var item in ordinary.Take(remaining - (reserveAudit ? 1 : 0)))
        {
            Add(item, "credit_weighted");
        }

        if (reserveAudit)
        {
            var audit = ordinary.Where(i => !selectedIds.Contains(i.ItemId) && i.State == AtomicEvidenceState.Supported)
                .OrderByDescending(i => i.EffectiveCredit)
                .ThenByDescending(i => i.Critical)
                .ThenBy(i => i.ItemId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (audit is not null)
            {
                Add(audit, "supported_audit");
            }
        }

        // Refill an unused audit slot; never duplicate a selected item.
        foreach (var item in ranked.Where(i => !selectedIds.Contains(i.ItemId)).Take(maxUnits - selected.Count))
        {
            Add(item, "credit_weighted");
        }

        return selected.AsReadOnly();
    }
}
