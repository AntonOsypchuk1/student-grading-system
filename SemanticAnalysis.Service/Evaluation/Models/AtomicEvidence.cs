namespace SemanticAnalysis.Service.Evaluation.Models;

public enum AtomicEvidenceState
{
    Unspecified = 0,
    Supported,
    Contradicted,
    InsufficientEvidence
}

// No score is supplied by the judge. Evidence IDs are request-local references.
public sealed record AtomicEvidence(
    string ItemId,
    AtomicEvidenceState State,
    IReadOnlyList<string> EvidenceIds,
    string Explanation);
