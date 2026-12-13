namespace SGS.Experiments.Models;

public sealed record MetricGroup(ReferenceKind ReferenceKind, WorkType? WorkType, int Cases, int Attempts,
    int Scored, int Failed, int LabeledScored, double FailureRate, double ReviewRate, double AutomaticCoverage,
    double? Mae, double? Rmse, double? Within10Points, double? Bias, double? OverestimationRate, double? UnderestimationRate,
    double? MeanLatencyMs, double? MeanRepeatedScoreRange, int RepeatedCases,
    int AutomaticLabeledScored, double? AutomaticMae, int LargeErrors, double? LargeErrorReviewRecall,
    int LabeledTaskAttempts = 0, int ComparedTaskAttempts = 0, double? TaskMae = null, double? TaskBias = null);
