using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;

namespace SGS.SemanticAnalysisTests;

public sealed class CriterionReviewPolicyTests
{
    private static CriterionRiskAssessment Criterion(string id, double indicator, double contribution,
        double unresolved = 0, bool critical = false) => new(id, indicator, contribution, 10,
            unresolved, indicator, critical, [])
        { EvidenceRiskIndicator = indicator, EvidenceRiskContribution = contribution };

    private static CreditRiskAssessment Risk(params CriterionRiskAssessment[] criteria) =>
        new(0.5, []) { Criteria = criteria };

    [Fact]
    public void Mandatory_criteria_exceed_advisory_budget_without_automatic_acceptance()
    {
        var risk = Risk(Criterion("a", .9, .09), Criterion("b", .3, .03, 1),
            Criterion("c", .2, .02, critical: true));
        var plan = CriterionReviewPolicy.Build(risk, 1);
        Assert.True(plan.BudgetExceeded);
        Assert.Equal(2, plan.MandatoryCount);
        Assert.Equal(2, plan.RecommendedCount);
        Assert.Equal(new[] { "c", "b" }, plan.Decisions.Where(d => d.Recommended).Select(d => d.CriterionId));
        Assert.Equal("critical_conflict", plan.Decisions[0].Reason);
        Assert.Equal("unresolved_credit", plan.Decisions[1].Reason);
        Assert.Equal("outside_review_budget", plan.Decisions[2].Reason);
        Assert.True(risk.RequiresReview);
    }

    [Fact]
    public void Local_risk_first_then_document_contribution_then_stable_id()
    {
        var plan = CriterionReviewPolicy.Build(Risk(Criterion("c", .5, .02), Criterion("d", .4, .1),
            Criterion("b", .5, .03), Criterion("a", .5000000000000001, .03)), 2);
        Assert.Equal(new[] { "a", "b", "c", "d" }, plan.Decisions.Select(d => d.CriterionId));
        Assert.Equal(2, plan.RecommendedCount);
        Assert.False(plan.BudgetExceeded);
    }

    [Fact]
    public void Zero_budget_keeps_only_mandatory_and_large_budget_is_bounded()
    {
        var risk = Risk(Criterion("a", .5, .05), Criterion("b", .2, .02, 1));
        Assert.Equal(1, CriterionReviewPolicy.Build(risk, 0).RecommendedCount);
        Assert.Equal(2, CriterionReviewPolicy.Build(risk, uint.MaxValue).RecommendedCount);
        Assert.Throws<ArgumentException>(() => CriterionReviewPolicy.Build(Risk(), 1));
    }
}
