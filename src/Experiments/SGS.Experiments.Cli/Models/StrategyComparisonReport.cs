namespace SGS.Experiments.Models;

public sealed record StrategyComparisonReport(string DatasetId, string DatasetVersion, string PreparedSha256,
    string SourceResultsSha256, string SourceMethod, string DeclaredModel, int PlannedAttempts, int PairedAttempts,
    IReadOnlyList<StrategyComparisonMethod> Methods);

public sealed record StrategyComparisonMethod(string Method, IReadOnlyList<MetricGroup> Metrics,
    IReadOnlyList<ComparisonAttempt> Attempts);

public sealed record ComparisonAttempt(string CaseId, int Repetition, double? ReferenceScore, double? Score,
    bool RequiresReview, double? RiskIndicator, string? Failure,
    IReadOnlyList<CriterionComparison>? CriterionComparisons = null);
