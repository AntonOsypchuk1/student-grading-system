using Google.Protobuf;
using SemanticAnalysis.Service.Protos;
using SGS.Experiments.Models;

namespace SGS.Experiments.Mappings;

public static class BenchmarkRequestMapper
{
    // Allowlist the evaluation payload: reference grades and provenance must not reach the evaluator.
    public static EvaluateDocumentRequest ToGrpcRequest(this BenchmarkCase source, string documentText,
        string pipeline, bool partialExtraction, PageComparisonInput? pageInput = null) => new()
    {
        DocumentText = documentText,
        Question = source.Question,
        MaxScore = source.MaxScore,
        Pipeline = pipeline,
        PartialExtraction = partialExtraction,
        PageCount = pageInput?.PageCount ?? 0,
        PdfContent = pageInput?.Pdf ?? ByteString.Empty,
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
