using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Evaluation.Risk;

public sealed class CreditRiskEstimator
{
    public CreditRiskAssessment Assess(AtomicScoreResult score, bool partialExtraction,
        IReadOnlySet<string>? agreedItemIds = null)
    {
        ArgumentNullException.ThrowIfNull(score);
        var items = score.Criteria.SelectMany(c => c.Items)
            .Select(item => AssessItem(item, partialExtraction, agreedItemIds?.Contains(item.Item.Id) == true))
            .ToArray();

        // EffectiveCredit already includes the criterion weight and submission scale.
        // Dividing each contribution first avoids overflow for large valid scales.
        var risk = items.Sum(i => (i.EffectiveCredit / score.MaxScore) * i.Uncertainty);
        return new CreditRiskAssessment(Math.Clamp(risk, 0, 1), Array.AsReadOnly(items));
    }

    private static AtomicItemRisk AssessItem(AtomicItemScore item, bool partialExtraction, bool agreed)
    {
        var factors = new List<string>();
        if (item.Item.Critical)
            factors.Add("critical_requirement");
        if (partialExtraction)
            factors.Add("partial_extraction");
        if (item.Issue is not null)
            factors.Add(item.Issue);
        if (item.State == AtomicEvidenceState.InsufficientEvidence)
            factors.Add("insufficient_evidence");
        if (item.State == AtomicEvidenceState.Contradicted)
            factors.Add("contradicted_requirement");
        factors.Add(agreed ? "verification_agreement" : "unverified_judgment");

        // These are experimental ordinal signals, not probabilities. Keep extraction uncertainty
        // independent of semantic agreement; use a bounded combination rather than a masking floor.
        var semantic = item.State == AtomicEvidenceState.InsufficientEvidence || item.Issue is not null ||
                       (item.State == AtomicEvidenceState.Contradicted && !agreed)
            ? 1.0 : agreed ? 0.125 : 0.25;
        var extraction = partialExtraction ? 0.25 : 0.0;
        var uncertainty = semantic + (1 - semantic) * extraction;

        return new AtomicItemRisk(item.Item.Id, item.State, item.EffectiveCredit, uncertainty,
            item.Item.Critical, factors.AsReadOnly())
        {
            SemanticUncertainty = semantic,
            ExtractionUncertainty = extraction,
            DistinctEvidenceGroup = item.Item.DistinctEvidenceGroup
        };
    }
}
