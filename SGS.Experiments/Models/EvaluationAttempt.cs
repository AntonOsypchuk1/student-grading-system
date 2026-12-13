using System.Text.Json;
using SGS.DocumentProcessing.Models;

namespace SGS.Experiments.Models;

public enum AttemptStatus { Scored, ExtractionUnavailable, InputTooLong, NoScore, InvalidResponse, RpcFailure }

public sealed record EvaluationAttempt(
    string CaseId,
    WorkType WorkType,
    ReferenceKind ReferenceKind,
    int Repetition,
    AttemptStatus Status,
    ExtractionStatus ExtractionStatus,
    double MaxScore,
    double? ReferenceScore,
    double? Score,
    bool RequiresReview,
    double? RiskIndicator,
    double? LatencyMs,
    string? MethodVersion,
    string? Failure,
    JsonElement? Response,
    IReadOnlyList<CriterionComparison>? CriterionComparisons = null)
{
    // Historical result lines remain readable by the offline strategy comparison.
    // Active grading never creates a retrieval trace.
    public JsonElement? Retrieval { get; init; }
    public string? InputMode { get; init; }
    public int? PageCount { get; init; }

    // A zero predicted from incomplete evidence is not a confirmed absence of credit.
    public IReadOnlyList<string> UncertainZeroCriterionIds { get; init; } = [];
}

public sealed record CriterionComparison(string CriterionId, double MaxScore, double ReferenceScore, double? Score);
