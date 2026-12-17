using SemanticAnalysis.Service.Protos;
using SGS.Grading;
using SGS.Experiments.Models;

namespace SGS.Experiments.Execution;

internal static class CriterionResponseValidator
{
    public static bool IsValidResponse(BenchmarkCase rubric, EvaluateDocumentResponse response)
    {
        if (response.MethodVersion != GradingStrategies.PageEvidence || response.Criteria.Count != rubric.Criteria.Count)
        {
            return false;
        }
        var expectedCriteria = rubric.Criteria.ToDictionary(criterion => criterion.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double weightedScore = 0;
        foreach (var result in response.Criteria)
        {
            if (!seen.Add(result.Id) || !expectedCriteria.TryGetValue(result.Id, out var criterion) ||
                !IsValidCriterion(result))
            {
                return false;
            }
            weightedScore += result.NormalizedScore * criterion.Weight;
        }
        double calculatedScore = weightedScore / rubric.Criteria.Sum(criterion => criterion.Weight) * rubric.MaxScore;
        return Math.Abs(response.Score - calculatedScore) <= 1e-8 * rubric.MaxScore;
    }

    private static bool IsValidCriterion(HybridCriterionResult result)
    {
        if (!IsNormalized(result.NormalizedScore) || result.Evidence.Count != 1)
        {
            return false;
        }
        var evidence = result.Evidence[0];
        return evidence.Source == GradingStrategies.PageSource && IsNormalized(evidence.NormalizedScore) &&
            Math.Abs(result.NormalizedScore - evidence.NormalizedScore) <= 1e-8;
    }

    private static bool IsNormalized(double score) => double.IsFinite(score) && score is >= 0 and <= 1;
}
