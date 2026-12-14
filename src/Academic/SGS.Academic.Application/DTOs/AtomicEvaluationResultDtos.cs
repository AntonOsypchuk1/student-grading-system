namespace SGS.Application.DTOs;

// Separate from status polling. These are provisional, teacher-only results, not final grades.
public sealed record AtomicEvaluationResultDto(
    AtomicEvaluationJobDto Job, string Availability, string? IntegrityFailureCode,
    AtomicExtractionSummaryDto? Extraction, AtomicRubricVersionDto? Rubric,
    string? SemanticRubricSha256, AtomicEvaluationPassDto? Initial, AtomicEvaluationPassDto? Verified,
    AtomicVerificationDto? Verification, IReadOnlyList<AtomicEvidenceFragmentDto> Evidence,
    IReadOnlyList<AtomicModelCallDto> ModelCalls);

public sealed record AtomicExtractionSummaryDto(string SnapshotId, string SourceSha256,
    string? ContextSha256, string ExtractionProfile, string EvidenceFormat, string Mode, string Format,
    string Status, int PageCount, bool HasFailure, IReadOnlyList<string> Warnings);

// Page numbers describe canonical context provenance, not a bounding box or proof of correctness.
public sealed record AtomicEvidenceFragmentDto(string Id, string Text, int StartOffset,
    IReadOnlyList<int> PageNumbers);

public sealed record AtomicJudgmentDto(string ItemId, string State, string Explanation,
    IReadOnlyList<string> EvidenceIds, IReadOnlyList<string> UnresolvedEvidenceIds,
    AtomicDistinctProofDto? DistinctProof);
public sealed record AtomicDistinctProofDto(string EvidenceId, string Text, bool ReferenceResolved);

public sealed record AtomicEvaluationPassDto(string MethodVersion, double CandidateScore, double MaxScore,
    double UnresolvedCredit, double ConditionalUpperScore, double RiskIndicator, double? EvidenceRiskIndicator,
    bool RequiresTeacherReview, double LatencyMs, IReadOnlyList<AtomicCriterionEvaluationDto> Criteria,
    AtomicReviewPlanDto? ReviewPlan);

public sealed record AtomicCriterionEvaluationDto(string Id, double MaxScore, double ConfirmedPoints,
    double UnresolvedPoints, AtomicCriterionRiskDto? Risk, IReadOnlyList<AtomicItemEvaluationDto> Items);
public sealed record AtomicCriterionRiskDto(double Indicator, double Contribution, double EffectiveCredit,
    double UnresolvedCredit, double MaximumItemUncertainty, bool HasCriticalConflict,
    double? DistinctProofGapFraction, double? EvidenceRiskIndicator, double? EvidenceRiskContribution,
    IReadOnlyList<string> Factors);
public sealed record AtomicItemEvaluationDto(AtomicJudgmentDto Judgment, string EffectiveState,
    double EffectiveCredit, string Issue, double Uncertainty, double SemanticUncertainty,
    double ExtractionUncertainty, IReadOnlyList<string> Factors);

public sealed record AtomicReviewPlanDto(string PolicyVersion, uint RequestedBudget, int RecommendedCount,
    int MandatoryCount, bool BudgetExceeded, IReadOnlyList<AtomicReviewDecisionDto> Decisions);
public sealed record AtomicReviewDecisionDto(string CriterionId, double Priority, bool Recommended,
    bool Mandatory, string Reason);

public sealed record AtomicVerificationDto(string Status, bool BudgetExhausted, int Invocations,
    double LatencyMs, string ContextMode, string ContextReason, IReadOnlyList<string> ContextFragmentIds,
    IReadOnlyList<AtomicSelectionDto> SelectedItems, IReadOnlyList<string> AgreedItemIds,
    IReadOnlyList<string> DisputedItemIds, IReadOnlyList<string> UnselectedItemIds,
    IReadOnlyList<AtomicJudgmentDto> InitialJudgments, IReadOnlyList<AtomicJudgmentDto> VerifierJudgments);
public sealed record AtomicSelectionDto(string ItemId, double Priority, string Reason);

// Never expose provider raw output, arbitrary protobuf JSON, response IDs or API credentials.
public sealed record AtomicModelCallDto(string Prompt, string PromptSha256, string RequestedModel,
    string Model, string Provider, string FinishReason, int Requests, int HttpStatus,
    bool TransportComparable, int? PromptTokens, int? CompletionTokens, int? TotalTokens,
    double? CostUsd, double? LatencyMs);
