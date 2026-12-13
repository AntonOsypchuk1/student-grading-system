namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed record AtomicItemScore(
    AtomicRubricItem Item,
    AtomicEvidence Judgment,
    AtomicEvidenceState State,
    double EffectiveCredit,
    string? Issue)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VisualReviewReason { get; init; }
}

public sealed record AtomicCriterionScore(
    string CriterionId,
    double MaxScore,
    double ConfirmedPoints,
    double UnresolvedPoints,
    IReadOnlyList<AtomicItemScore> Items);

// A candidate conditioned on the supplied judgments, not a verified final grade.
public sealed record AtomicScoreResult(
    string RubricSha256,
    double MaxScore,
    double CandidateScore,
    double UnresolvedCredit,
    double ConditionalUpperScore,
    IReadOnlyList<AtomicCriterionScore> Criteria)
{
    // v1 has no calibrated acceptance policy.
    public bool RequiresReview => true;
}
