using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Models;

// The first-pass output is retained unchanged for scoring and later verification.
public sealed record AtomicEvidenceBatch(
    string RubricSha256,
    IReadOnlyList<EvidenceFragment> Fragments,
    IReadOnlyList<AtomicEvidence> Judgments);
