namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed record Evidence(string CriterionId, string Source, double NormalizedScore,
    IReadOnlyList<string> Quotes, IReadOnlyList<string> MissingRequiredConcepts, string Explanation,
    bool HadRetry = false)
{
    // Request-local fragment IDs; empty for quotation-based providers.
    public IReadOnlyList<string> EvidenceIds { get; init; } = [];
    public IReadOnlyList<PageEvidenceObservation> PageObservations { get; init; } = [];
    public IReadOnlyList<string> CitationIssues { get; init; } = [];
}

public sealed record PageEvidenceObservation(int Page, string Observation);
