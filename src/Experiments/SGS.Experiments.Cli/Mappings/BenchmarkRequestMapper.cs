using SemanticAnalysis.Service.Protos;
using SGS.Experiments.Models;
using SGS.Grading;

namespace SGS.Experiments.Mappings;

public static class BenchmarkRequestMapper
{
    // Allowlist the evaluation payload: reference grades and provenance must not reach the evaluator.
    public static EvaluateDocumentRequest ToGrpcRequest(this BenchmarkCase source,
        PageComparisonInput input, bool partialExtraction) => new()
    {
        DocumentText = input.Text,
        Question = source.Question,
        MaxScore = source.MaxScore,
        Pipeline = GradingStrategies.PageEvidence,
        PartialExtraction = partialExtraction,
        PageCount = input.PageCount,
        PdfContent = input.Pdf,
        Criteria = { source.Criteria.Select(MapCriterion) }
    };

    private static EvaluationCriterion MapCriterion(BenchmarkCriterion source) => new()
    {
        Id = source.Id,
        Description = source.Description,
        MaxScore = source.MaxScore,
        Weight = source.Weight,
        Concepts = { source.Concepts.Select(MapConcept) }
    };

    private static ExpectedConcept MapConcept(BenchmarkConcept source) => new()
    {
        Id = source.Id,
        Required = source.Required,
        Alternatives = { source.Alternatives }
    };
}
