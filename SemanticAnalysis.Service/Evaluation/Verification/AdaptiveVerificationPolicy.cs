using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Evaluation.Verification;

public sealed class AdaptiveVerificationPolicy
{
    public const int MaxUnits = 4;

    public IReadOnlyList<VerificationSelection> Select(CreditRiskAssessment risk, int maxUnits = MaxUnits)
    {
        ArgumentNullException.ThrowIfNull(risk);
        if (maxUnits is < 0 or > MaxUnits)
            throw new ArgumentOutOfRangeException(nameof(maxUnits));

        var ranked = risk.Items.Where(i => i.Uncertainty > 0)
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

        // Hard critical uncertainty takes precedence, even over larger point values.
        foreach (var item in ranked.Where(i => i.Critical && i.Uncertainty == 1).Take(maxUnits))
            Add(item, "critical_conflict");

        var remaining = maxUnits - selected.Count;
        var ordinary = ranked.Where(i => !selectedIds.Contains(i.ItemId)).ToArray();
        var reserveAudit = maxUnits > 1 && remaining > 0 &&
                           ordinary.Any(i => i.State == AtomicEvidenceState.Supported);
        foreach (var item in ordinary.Take(remaining - (reserveAudit ? 1 : 0)))
            Add(item, "credit_weighted");

        if (reserveAudit)
        {
            var audit = ordinary.Where(i => !selectedIds.Contains(i.ItemId) && i.State == AtomicEvidenceState.Supported)
                .OrderByDescending(i => i.EffectiveCredit)
                .ThenByDescending(i => i.Critical)
                .ThenBy(i => i.ItemId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (audit is not null)
                Add(audit, "supported_audit");
        }

        // Refill an unused audit slot; never duplicate a selected item.
        foreach (var item in ranked.Where(i => !selectedIds.Contains(i.ItemId)).Take(maxUnits - selected.Count))
            Add(item, "credit_weighted");

        return selected.AsReadOnly();
    }
}
