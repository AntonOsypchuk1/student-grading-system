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

// A scheduling/review indicator, not a calibrated probability of grading error.
public sealed record CreditRiskAssessment(double Indicator, IReadOnlyList<AtomicItemRisk> Items)
{
    public bool RequiresReview => true;
}
