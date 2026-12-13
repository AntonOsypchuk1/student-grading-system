using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests;

public sealed class VisualExtractionRiskTests
{
    [Theory]
    [InlineData(AtomicEvidenceState.Supported)]
    [InlineData(AtomicEvidenceState.Contradicted)]
    public void Uncertain_visual_only_judgment_retains_raw_state_and_withholds_credit(AtomicEvidenceState state)
    {
        var batch = Batch(StructuredEvidenceFormat.WrapRecognition(
            StructuredEvidenceFormat.VisualUncertain + "\n" + new string('a', 400) + "\nAmbiguous arrow", "img-000001"), state);
        var initial = new AtomicRubricScorer().Score(Rubric(), batch);
        var final = new AtomicRubricScorer().Score(Rubric(), batch, applyDeterministicChecks: true);
        var item = Assert.Single(Assert.Single(final.Criteria).Items);
        Assert.Equal(state, Assert.Single(Assert.Single(initial.Criteria).Items).State);
        Assert.Equal(state, item.Judgment.State);
        Assert.Equal(AtomicEvidenceState.InsufficientEvidence, item.State);
        Assert.Equal("visual_evidence_unresolved", item.Issue);
        Assert.Equal(10, final.UnresolvedCredit);
        var risk = new CreditRiskEstimator().Assess(final, true, new HashSet<string> { "a" });
        Assert.Equal(0.5, Assert.Single(risk.Items).ExtractionUncertainty);
        Assert.True(Assert.Single(CriterionReviewPolicy.Build(risk, 0).Decisions).Mandatory);
        Assert.Empty(new AdaptiveVerificationPolicy().Select(risk));
    }

    [Fact]
    public void Unavailable_status_is_not_achievement_evidence()
    {
        var batch = Batch(StructuredEvidenceFormat.WrapRecognition(
            StructuredEvidenceFormat.VisualUnavailable + "\nNo usable visual interpretation.", "img-000001"));
        var score = new AtomicRubricScorer().Score(Rubric(), batch, applyDeterministicChecks: true);
        Assert.Equal(0, score.CandidateScore);
        Assert.Equal(10, score.UnresolvedCredit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Provisional_vision_or_ocr_with_unavailable_vision_retains_candidate_but_requires_review(bool vision)
    {
        string text = vision
            ? StructuredEvidenceFormat.WrapRecognition(StructuredEvidenceFormat.VisualProvisional + "\nObserved output", "img-000001")
            : StructuredEvidenceFormat.WrapVisual(StructuredEvidenceFormat.VisualUnavailable + "\nObserved output", false, "img-000001");
        var score = new AtomicRubricScorer().Score(Rubric(), Batch(text), applyDeterministicChecks: true);
        Assert.Equal(10, score.CandidateScore);
        Assert.Equal(0, score.UnresolvedCredit);
        var risk = new CreditRiskEstimator().Assess(score, false);
        var plan = CriterionReviewPolicy.Build(risk, 0);
        Assert.Equal(vision ? "visual_evidence_unverified" : "visual_evidence_uncertain", Assert.Single(plan.Decisions).Reason);
        Assert.True(plan.BudgetExceeded);
    }

    [Fact]
    public void Readable_visual_with_caveats_keeps_credit_provisional_but_retains_elevated_review_risk()
    {
        var batch = Batch(StructuredEvidenceFormat.WrapRecognition(
            StructuredEvidenceFormat.VisualLimited + "\nObserved output\nLimitation: Other results not shown.", "img-000001"));
        var score = new AtomicRubricScorer().Score(Rubric(), batch, applyDeterministicChecks: true);
        Assert.Equal(10, score.CandidateScore);
        Assert.Equal(0, score.UnresolvedCredit);
        var risk = new CreditRiskEstimator().Assess(score, false, new HashSet<string> { "a" });
        Assert.Equal(0.5, Assert.Single(risk.Items).ExtractionUncertainty);
        Assert.True(Assert.Single(CriterionReviewPolicy.Build(risk, 0).Decisions).Mandatory);
    }

    [Fact]
    public void Native_evidence_and_legacy_ocr_do_not_gain_new_review_flags()
    {
        foreach (string text in new[] { "Native output", StructuredEvidenceFormat.WrapVisual("Legacy OCR", false, "img-000001") })
        {
            var score = new AtomicRubricScorer().Score(Rubric(), Batch(text), applyDeterministicChecks: true);
            var risk = new CreditRiskEstimator().Assess(score, false);
            Assert.Equal(10, score.CandidateScore);
            Assert.Null(Assert.Single(Assert.Single(score.Criteria).Items).VisualReviewReason);
            Assert.False(Assert.Single(CriterionReviewPolicy.Build(risk, 0).Decisions).Mandatory);
        }
    }

    [Fact]
    public void Mixed_native_and_uncertain_visual_citations_remain_provisional_with_review()
    {
        string text = "Native output\n\n" + StructuredEvidenceFormat.WrapRecognition(
            StructuredEvidenceFormat.VisualUncertain + "\nAmbiguous arrow", "img-000001");
        var batch = Batch(text);
        batch = batch with { Judgments = [batch.Judgments[0] with { EvidenceIds = batch.Fragments.Select(f => f.Id).ToArray() }] };
        var score = new AtomicRubricScorer().Score(Rubric(), batch, applyDeterministicChecks: true);
        Assert.Equal(10, score.CandidateScore);
        Assert.True(Assert.Single(CriterionReviewPolicy.Build(new CreditRiskEstimator().Assess(score, false), 0).Decisions).Mandatory);
    }

    private static AtomicRubric Rubric() => new("visual", "1", 10,
        [new("criterion", 10, 1, [new("a", 10, "Requirement", "Observed evidence required.")])]);

    private static AtomicEvidenceBatch Batch(string text, AtomicEvidenceState state = AtomicEvidenceState.Supported)
    {
        var fragments = EvidenceFragmentCatalog.Create(StructuredEvidenceFormat.Header + "\n\n" + text);
        return new(Rubric().Sha256, fragments, [new("a", state, [fragments.Last().Id], "Fixture judgment.")]);
    }
}
