namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed record AtomicRubricItem(
    string Id,
    double Points,
    string Requirement,
    string EvidenceRule,
    bool Critical = false,
    string? DistinctEvidenceGroup = null,
    string? DeterministicCheck = null);
