using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;

namespace SGS.SemanticAnalysisTests;

public sealed class CriterionRiskTests
{
    [Fact]
    public void Criterion_risk_is_local_and_contributions_reconstruct_document_risk()
    {
        var rubric = new AtomicRubric("a", "v1", 100,
            [new AtomicRubricCriterion("c1", 10, 3,
                [new("a", 4, "A", "Proof"), new("b", 6, "B", "Proof")]),
             new AtomicRubricCriterion("c2", 20, 1,
                [new("c", 20, "C", "Proof", Critical: true)])]);
        var score = new AtomicRubricScorer().Score(rubric,
            [new AtomicEvidence("a", AtomicEvidenceState.Supported, ["E0001"], "Proof"),
             new AtomicEvidence("b", AtomicEvidenceState.Contradicted, ["E0002"], "Conflict"),
             new AtomicEvidence("c", AtomicEvidenceState.InsufficientEvidence, [], "Missing")],
            ["E0001", "E0002"]);
        var estimator = new CreditRiskEstimator();
        var risk = estimator.Assess(score, false);
        var c1 = risk.Criteria.Single(c => c.CriterionId == "c1");
        var c2 = risk.Criteria.Single(c => c.CriterionId == "c2");
        Assert.Equal(0.7, c1.Indicator, 8);
        Assert.Equal(0.525, c1.Contribution, 8);
        Assert.Equal(75, c1.EffectiveCredit, 8);
        Assert.Equal(0, c1.UnresolvedCredit, 8);
        Assert.Equal(1, c1.MaximumItemUncertainty, 8);
        Assert.False(c1.HasCriticalConflict);
        Assert.Equal(1, c2.Indicator, 8);
        Assert.Equal(25, c2.UnresolvedCredit, 8);
        Assert.True(c2.HasCriticalConflict);
        Assert.Contains("insufficient_evidence", c2.Factors);
        Assert.Equal(0.775, risk.Indicator, 8);
        Assert.Equal(risk.Indicator, risk.Criteria.Sum(c => c.Contribution), 8);
        Assert.True(risk.RequiresReview);
        var agreed = estimator.Assess(score, true, new HashSet<string> { "b" });
        Assert.Equal(0.38125, agreed.Criteria[0].Indicator, 8);
        Assert.Equal(agreed.Indicator, agreed.Criteria.Sum(c => c.Contribution), 8);
        Assert.Equal(1, agreed.Criteria[1].Indicator, 8);
    }

    [Fact]
    public void Small_critical_item_does_not_disappear_in_average()
    {
        var rubric = new AtomicRubric("a", "v1", 10,
            [new AtomicRubricCriterion("c1", 100, 1,
                [new("a", 99, "A", "Proof"), new("b", 1, "B", "Proof", Critical: true)])]);
        var score = new AtomicRubricScorer().Score(rubric,
            [new AtomicEvidence("a", AtomicEvidenceState.Supported, ["E0001"], "Proof"),
             new AtomicEvidence("b", AtomicEvidenceState.InsufficientEvidence, [], "Missing")], ["E0001"]);
        var risk = Assert.Single(new CreditRiskEstimator().Assess(score, false).Criteria);
        Assert.Equal(0.2575, risk.Indicator, 8);
        Assert.Equal(1, risk.MaximumItemUncertainty, 8);
        Assert.True(risk.HasCriticalConflict);
        Assert.Equal(0.1, risk.UnresolvedCredit, 8);
    }
}
