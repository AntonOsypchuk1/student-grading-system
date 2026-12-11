namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed record AtomicItemRisk(
    string ItemId,
    AtomicEvidenceState State,
    double EffectiveCredit,
    double Uncertainty,
    bool Critical,
    IReadOnlyList<string> Factors)
{
    public double Priority => EffectiveCredit * Uncertainty;
    public double SemanticUncertainty { get; init; }
    public double ExtractionUncertainty { get; init; }
    public string? DistinctEvidenceGroup { get; init; }
}

// Indicator is local to this criterion; Contribution is on the document risk scale.
// EffectiveCredit and UnresolvedCredit are measured in document-grade points.
public sealed record CriterionRiskAssessment(
    string CriterionId,
    double Indicator,
    double Contribution,
    double EffectiveCredit,
    double UnresolvedCredit,
    double MaximumItemUncertainty,
    bool HasCriticalConflict,
    IReadOnlyList<string> Factors)
{
    public double DistinctProofGapFraction { get; init; }
    public double EvidenceRiskIndicator { get; init; }
    public double EvidenceRiskContribution { get; init; }
}

// A scheduling/review indicator, not a calibrated probability of grading error.
public sealed record CreditRiskAssessment(double Indicator, IReadOnlyList<AtomicItemRisk> Items)
{
    public IReadOnlyList<CriterionRiskAssessment> Criteria { get; init; } = [];
    // Experimental diagnostic for advisory review; existing Indicator and scheduling remain unchanged.
    public double EvidenceRiskIndicator { get; init; }
    public bool RequiresReview => true;
}
