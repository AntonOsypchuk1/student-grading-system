using SemanticAnalysis.Service.Protos;
using SGS.Application.Models.DocumentProcessing;
using SGS.Application.Services.Document.Processing;
using SGS.Grading;

namespace SGS.Experiments;

internal static class RetrievalGradingPolicy
{
    public static void ValidatePipeline(string pipeline)
    {
        if (pipeline is not (GradingStrategies.LlmOnly or GradingStrategies.CriterionWise))
        {
            throw new ArgumentException("Retrieval experiments require an LLM-only grading strategy.");
        }
    }

    public static bool IsValidResponse(BenchmarkCase rubric, string pipeline, EvaluateDocumentResponse response)
    {
        if (response.MethodVersion != pipeline || response.Criteria.Count != rubric.Criteria.Count)
        {
            return false;
        }
        var expectedSource = GradingStrategies.RequiredSources(pipeline).Single();
        var expectedCriteria = rubric.Criteria.ToDictionary(criterion => criterion.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double weightedScore = 0;
        foreach (var result in response.Criteria)
        {
            if (!seen.Add(result.Id) || !expectedCriteria.TryGetValue(result.Id, out var criterion))
            {
                return false;
            }
            if (!IsValidCriterion(result, expectedSource))
            {
                return false;
            }
            weightedScore += result.NormalizedScore * criterion.Weight;
        }
        var calculatedScore = weightedScore / rubric.Criteria.Sum(criterion => criterion.Weight) * rubric.MaxScore;
        return Math.Abs(response.Score - calculatedScore) <= 1e-8 * rubric.MaxScore;
    }

    private static bool IsValidCriterion(HybridCriterionResult result, string expectedSource)
    {
        if (!IsNormalized(result.NormalizedScore) || result.Evidence.Count != 1)
        {
            return false;
        }
        var evidence = result.Evidence[0];
        if (evidence.Source != expectedSource || !IsNormalized(evidence.NormalizedScore) ||
            Math.Abs(result.NormalizedScore - evidence.NormalizedScore) > 1e-8)
        {
            return false;
        }
        return evidence.NormalizedScore == 0 || evidence.Quotes.Count > 0;
    }

    private static bool IsNormalized(double score) => double.IsFinite(score) && score is >= 0 and <= 1;

    public static bool RequiresReview(EvaluateDocumentResponse response, EvidenceContext context,
        PreparedCase submission, IReadOnlyList<QuoteTrace> quotes)
    {
        if (response.RequiresTeacherReview || submission.Status != ExtractionStatus.Complete)
        {
            return true;
        }
        if (context.Trace.EffectiveMode != EvidenceRetrievalModes.FullDocument)
        {
            return true;
        }
        return quotes.Any(quote => quote.Citations.Count == 0 ||
            quote.Citations.Any(citation => citation.SourceKind == EvidenceSourceKind.DiagramReconstruction));
    }
}
