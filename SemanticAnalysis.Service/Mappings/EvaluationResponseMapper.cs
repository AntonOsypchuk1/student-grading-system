using Riok.Mapperly.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Protos;

namespace SemanticAnalysis.Service.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
internal static partial class EvaluationResponseMapper
{
    public static EvaluateDocumentResponse ToResponse(this EvaluationResult source, ModelCallDiagnostics? modelCall)
    {
        var response = new EvaluateDocumentResponse
        {
            MaxScore = source.MaxScore,
            RiskIndicator = source.Risk.Indicator,
            RequiresTeacherReview = source.Risk.RequiresTeacherReview,
            RiskFactors = { source.Risk.Factors },
            MethodVersion = source.MethodVersion,
            Criteria = { source.Criteria.Select(MapCriterion) }
        };

        if (modelCall is not null)
        {
            response.ModelCall = modelCall;
        }

        // An absent score must remain absent; zero is a valid score.
        if (source.Score.HasValue)
        {
            response.Score = source.Score.Value;
        }

        return response;
    }

    public static EvaluateCriteriaResponse ToResponse(this EvidenceBatch source, EvaluateCriteriaRequest request) => new()
    {
        CriteriaResults = { source.Items.Select(e => MapLegacyCriterion(e, request.Criteria.Single(c => c.Id == e.CriterionId))) }
    };

    public static GenerateSummaryResponse ToResponse(this SummaryOutput source) => new()
    {
        Summary = source.Summary,
        Strengths = { source.Strengths },
        Improvements = { source.Improvements }
    };

    private static CriterionResultResponse MapLegacyCriterion(Evidence source, CriterionInfoRequest criterion) => new()
    {
        Id = source.CriterionId,
        Title = criterion.Title,
        Score = source.NormalizedScore * 100,
        Weight = criterion.Weight,
        Justification = source.Explanation
    };

    private static HybridCriterionResult MapCriterion(CriterionEvaluation source)
    {
        var result = MapCriterionFields(source);
        result.Evidence.AddRange(source.Evidence.Select(MapEvidence));
        return result;
    }

    [MapProperty(nameof(CriterionEvaluation.LlmWeight), nameof(HybridCriterionResult.EffectiveLlmWeight))]
    [MapperIgnoreTarget(nameof(HybridCriterionResult.Evidence))]
    private static partial HybridCriterionResult MapCriterionFields(CriterionEvaluation source);

    private static GradingEvidence MapEvidence(Evidence source)
    {
        var result = MapEvidenceFields(source);
        result.Quotes.AddRange(source.Quotes);
        result.MissingRequiredConcepts.AddRange(source.MissingRequiredConcepts);
        result.EvidenceIds.AddRange(source.EvidenceIds);
        result.PageObservations.AddRange(source.PageObservations.Select(MapPageObservation));
        result.CitationIssues.AddRange(source.CitationIssues);
        return result;
    }

    [MapperIgnoreTarget(nameof(GradingEvidence.Quotes))]
    [MapperIgnoreTarget(nameof(GradingEvidence.MissingRequiredConcepts))]
    [MapperIgnoreTarget(nameof(GradingEvidence.EvidenceIds))]
    [MapperIgnoreTarget(nameof(GradingEvidence.PageObservations))]
    [MapperIgnoreTarget(nameof(GradingEvidence.CitationIssues))]
    private static partial GradingEvidence MapEvidenceFields(Evidence source);

    private static partial PageObservation MapPageObservation(PageEvidenceObservation source);
}
