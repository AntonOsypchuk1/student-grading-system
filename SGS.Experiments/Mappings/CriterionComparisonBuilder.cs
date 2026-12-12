using SGS.Experiments.Models;

namespace SGS.Experiments.Mappings;

public static class CriterionComparisonBuilder
{
    public static IReadOnlyList<CriterionComparison>? Build(BenchmarkCase c, IEnumerable<(string Id, double Score)> results)
    {
        if (c.Reference.Criteria is null)
        {
            return null;
        }

        var scores = results.ToLookup(r => r.Id, StringComparer.Ordinal);
        var rubric = c.Criteria.ToDictionary(x => x.Id, StringComparer.Ordinal);
        return c.Reference.Criteria.Select(label =>
        {
            var criterion = rubric[label.CriterionId];
            var matches = scores[label.CriterionId].ToArray();
            double? score = matches.Length == 1 && double.IsFinite(matches[0].Score) && matches[0].Score is >= 0 and <= 1
                ? matches[0].Score * criterion.MaxScore : null;
            return new CriterionComparison(label.CriterionId, criterion.MaxScore, label.Score, score);
        }).ToArray();
    }
}
