using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Evaluation.Risk;

public sealed record CriterionReviewDecision(string CriterionId, double Priority,
    bool Recommended, bool Mandatory, string Reason);

public sealed record CriterionReviewPlan(uint RequestedBudget, int RecommendedCount,
    int MandatoryCount, IReadOnlyList<CriterionReviewDecision> Decisions)
{
    public bool BudgetExceeded => RecommendedCount > RequestedBudget;
}

// Advisory prioritization only. Never authorizes automatic acceptance of a grade.
public static class CriterionReviewPolicy
{
    public const string Version = "criterion-review-evidence-v3";

    public static CriterionReviewPlan Build(CreditRiskAssessment risk, uint budget)
    {
        ArgumentNullException.ThrowIfNull(risk);
        if (risk.Criteria.Count == 0)
        {
            throw new ArgumentException("Criterion risk assessments are required.", nameof(risk));
        }

        // Mandatory safeguards may exceed a requested budget. Round only ranking keys to
        // avoid treating floating-point noise as a meaningful difference in priority.
        var ordered = risk.Criteria.OrderByDescending(IsMandatory)
            .ThenByDescending(c => c.HasCriticalConflict)
            .ThenByDescending(c => Math.Round(c.EvidenceRiskIndicator, 10))
            .ThenByDescending(c => Math.Round(c.EvidenceRiskContribution, 10))
            .ThenBy(c => c.CriterionId, StringComparer.Ordinal).ToArray();
        int mandatoryCount = ordered.Count(IsMandatory);
        int count = Math.Max(mandatoryCount, (int)Math.Min(budget, (uint)ordered.Length));
        var decisions = ordered.Select((c, index) => new CriterionReviewDecision(c.CriterionId,
            c.EvidenceRiskIndicator, index < count, IsMandatory(c),
            c.HasCriticalConflict ? "critical_conflict" : c.UnresolvedCredit > 0 ? "unresolved_credit" :
            c.Factors.Contains(VisualEvidenceReview.UncertainReason) ? VisualEvidenceReview.UncertainReason :
            c.Factors.Contains(VisualEvidenceReview.ProvisionalReason) ? VisualEvidenceReview.ProvisionalReason :
            index < count ? "risk_priority" : "outside_review_budget")).ToArray();
        return new(budget, count, mandatoryCount, Array.AsReadOnly(decisions));
    }

    private static bool IsMandatory(CriterionRiskAssessment c) => c.HasCriticalConflict || c.UnresolvedCredit > 0 ||
        c.Factors.Contains(VisualEvidenceReview.UncertainReason) || c.Factors.Contains(VisualEvidenceReview.ProvisionalReason);
}
