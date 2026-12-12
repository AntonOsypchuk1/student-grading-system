namespace SGS.Experiments.Models;

public enum ReferenceKind
{
    Unlabeled,
    Synthetic,
    Teacher,
    Provisional
}

public enum WorkType
{
    Theoretical,
    Laboratory,
    Programming
}

public sealed record BenchmarkDataset(
    string Id,
    string Version,
    IReadOnlyList<BenchmarkCase> Cases);

public sealed record BenchmarkCase(
    string Id,
    WorkType WorkType,
    string Question,
    double MaxScore,
    IReadOnlyList<BenchmarkCriterion> Criteria,
    ReferenceGrade Reference,
    string? SubmissionFile = null,
    string? SubmissionText = null);

public sealed record BenchmarkCriterion(
    string Id,
    string Description,
    double MaxScore,
    double Weight,
    IReadOnlyList<BenchmarkConcept> Concepts);

public sealed record BenchmarkConcept(
    string Id,
    IReadOnlyList<string> Alternatives,
    bool Required = false);

public sealed record ReferenceGrade(
    ReferenceKind Kind,
    double? Score,
    string Note,
    IReadOnlyList<CriterionReference>? Criteria = null);

public sealed record CriterionReference(string CriterionId, double Score, string Note, IReadOnlyList<int> Pages);
