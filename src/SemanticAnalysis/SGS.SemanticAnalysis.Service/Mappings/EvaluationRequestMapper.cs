using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Protos;
using SGS.Grading;
using InternalConcept = SemanticAnalysis.Service.Evaluation.Models.ExpectedConcept;

namespace SemanticAnalysis.Service.Mappings;

internal static class EvaluationRequestMapper
{
    public static EvaluationRequest ToEvaluationRequest(this EvaluateDocumentRequest source) => new(
        source.DocumentText,
        source.Question,
        source.Criteria.Select(MapCriterion).ToList(),
        source.HasMaxScore ? source.MaxScore : 100,
        string.IsNullOrEmpty(source.Pipeline) ? GradingStrategies.PageEvidence : source.Pipeline,
        source.PartialExtraction)
    {
        PdfContent = source.PdfContent.IsEmpty ? null : source.PdfContent.ToByteArray(),
        PageCount = source.PageCount,
        ExpectedModel = source.ExpectedModel,
        ExpectedProvider = source.ExpectedProvider,
        ExpectedMaxTokens = source.ExpectedMaxTokens
    };

    private static RubricCriterion MapCriterion(EvaluationCriterion source) => new(
        source.Id,
        source.Description,
        source.MaxScore,
        source.Weight,
        source.Concepts.Select(c => new InternalConcept(c.Id, c.Alternatives.ToList(), c.Required)).ToList());
}
