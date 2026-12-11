namespace SemanticAnalysis.Service.Evaluation.Models;

public enum AtomicVerificationStatus { Skipped, Completed, Failed }

public sealed record VerificationSelection(string ItemId, double Priority, string Reason);

// Keep both passes, including rejected typed verifier output when available.
// A completed pass does not imply that all selected judgments were resolved.
public sealed record AtomicVerificationResult(
    AtomicEvidenceBatch InitialBatch,
    AtomicScoreResult InitialScore,
    CreditRiskAssessment InitialRisk,
    int MaxVerificationUnits,
    IReadOnlyList<VerificationSelection> Selections,
    AtomicVerificationStatus Status,
    IReadOnlyList<AtomicEvidence> VerifierJudgments,
    IReadOnlyList<string> AgreedItemIds,
    IReadOnlyList<string> DisputedItemIds,
    string? FailureReason,
    AtomicEvidenceBatch FinalBatch,
    AtomicScoreResult FinalScore,
    CreditRiskAssessment FinalRisk)
{
    public string VerificationContextMode { get; init; } = "none";
    public string VerificationContextReason { get; init; } = "not_invoked";
    public IReadOnlyList<string> VerificationFragmentIds { get; init; } = [];

    public int VerificationInvocations => Status == AtomicVerificationStatus.Skipped ? 0 : 1;

    public IReadOnlyList<string> UnselectedItemIds => InitialRisk.Items
        .Where(i => i.Uncertainty > 0 && !Selections.Any(s => s.ItemId == i.ItemId))
        .Select(i => i.ItemId).ToArray();

    public bool BudgetExhausted => Selections.Count >= MaxVerificationUnits && UnselectedItemIds.Count > 0;
}
