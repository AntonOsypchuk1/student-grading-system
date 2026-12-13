using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests;

public sealed class EvidenceRiskSignalTests
{
    [Fact]
    public void Shadow_risk_flags_unverified_distinct_support_without_changing_baseline()
    {
        var rubric = new AtomicRubric("a", "v1", 100,
            [new AtomicRubricCriterion("c1", 10, 3,
                [new("a", 5, "A", "Proof", DistinctEvidenceGroup: "g"), new("b", 5, "B", "Proof", DistinctEvidenceGroup: "g")]),
             new AtomicRubricCriterion("c2", 10, 1, [new("c", 10, "C", "Proof")])]);
        var score = new AtomicRubricScorer().Score(rubric,
            [new AtomicEvidence("a", AtomicEvidenceState.Supported, ["E0001"], "Proof"),
             new AtomicEvidence("b", AtomicEvidenceState.Supported, ["E0002"], "Proof"),
             new AtomicEvidence("c", AtomicEvidenceState.Supported, ["E0003"], "Proof")],
            ["E0001", "E0002", "E0003"]);
        var risk = new CreditRiskEstimator().Assess(score, true);
        Assert.Equal(100, score.CandidateScore, 8);
        Assert.Equal(0.4375, risk.Indicator, 8);
        Assert.Equal(1, risk.Criteria[0].DistinctProofGapFraction, 8);
        Assert.Equal(0.578125, risk.Criteria[0].EvidenceRiskIndicator, 8);
        Assert.Equal(0.4375, risk.Criteria[1].EvidenceRiskIndicator, 8);
        Assert.Equal(0.54296875, risk.EvidenceRiskIndicator, 8);
        Assert.Equal(risk.EvidenceRiskIndicator, risk.Criteria.Sum(c => c.EvidenceRiskContribution), 8);
        Assert.True(risk.RequiresReview);
        Assert.Equal(0.4375, risk.Items[0].Uncertainty, 8);
        var agreed = new CreditRiskEstimator().Assess(score, true, new HashSet<string> { "a" });
        Assert.Equal(0.5, agreed.Criteria[0].DistinctProofGapFraction, 8);
    }

    [Fact]
    public void Exact_proof_and_unresolved_items_do_not_receive_extra_penalty()
    {
        var rubric = new AtomicRubric("a", "v1", 100,
            [new AtomicRubricCriterion("c", 10, 1,
                [new("a", 5, "A", "Proof", DistinctEvidenceGroup: "g"), new("b", 5, "B", "Proof", DistinctEvidenceGroup: "g")])]);
        var batch = new AtomicEvidenceBatch(rubric.Sha256, [new EvidenceFragment("E0001", "Event A.", 0)],
            [new AtomicEvidence("a", AtomicEvidenceState.Supported, ["E0001"], "Proof") { DistinctProof = new("E0001", "Event A.") },
             new AtomicEvidence("b", AtomicEvidenceState.InsufficientEvidence, [], "Missing")]);
        var risk = new CreditRiskEstimator().Assess(new AtomicRubricScorer().Score(rubric, batch), false);
        Assert.Equal(0, risk.Criteria[0].DistinctProofGapFraction, 8);
        Assert.Equal(risk.Indicator, risk.EvidenceRiskIndicator, 8);
    }
}
