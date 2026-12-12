using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Grading;
using SGS.Experiments.Models;

namespace SGS.Experiments.Retrieval;

internal static class RetrievalGradingPolicy
{
    public static void ValidatePipeline(string pipeline)
    {
        if (pipeline is not (GradingStrategies.LlmOnly or GradingStrategies.CriterionWise or GradingStrategies.EvidenceGrounded))
        {
            throw new ArgumentException("Retrieval experiments require an LLM-only grading strategy.");
        }
    }

    public static bool IsValidResponse(BenchmarkCase rubric, string pipeline, EvaluateDocumentResponse response,
        string documentText)
    {
        if (response.MethodVersion != pipeline || response.Criteria.Count != rubric.Criteria.Count)
        {
            return false;
        }
        string expectedSource = GradingStrategies.RequiredSources(pipeline).Single();
        var expectedCriteria = rubric.Criteria.ToDictionary(criterion => criterion.Id, StringComparer.Ordinal);
        var fragments = pipeline == GradingStrategies.EvidenceGrounded
            ? EvidenceFragmentCatalog.Create(documentText).ToDictionary(fragment => fragment.Id, fragment => fragment.Text, StringComparer.Ordinal)
            : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double weightedScore = 0;
        foreach (var result in response.Criteria)
        {
            if (!seen.Add(result.Id) || !expectedCriteria.TryGetValue(result.Id, out var criterion))
            {
                return false;
            }
            if (!IsValidCriterion(result, expectedSource, fragments))
            {
                return false;
            }
            weightedScore += result.NormalizedScore * criterion.Weight;
        }
        double calculatedScore = weightedScore / rubric.Criteria.Sum(criterion => criterion.Weight) * rubric.MaxScore;
        return Math.Abs(response.Score - calculatedScore) <= 1e-8 * rubric.MaxScore;
    }

    private static bool IsValidCriterion(HybridCriterionResult result, string expectedSource,
        IReadOnlyDictionary<string, string>? fragments)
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
        if (fragments is not null)
        {
            if (evidence.EvidenceIds.Count != evidence.Quotes.Count ||
                evidence.EvidenceIds.Distinct(StringComparer.Ordinal).Count() != evidence.EvidenceIds.Count)
            {
                return false;
            }

            for (int index = 0; index < evidence.EvidenceIds.Count; index++)
            {
                if (!fragments.TryGetValue(evidence.EvidenceIds[index], out string? text) || text != evidence.Quotes[index])
                {
                    return false;
                }
            }
        }
        return expectedSource == GradingStrategies.PageSource || evidence.NormalizedScore == 0 || evidence.Quotes.Count > 0;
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
