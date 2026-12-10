using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Evaluation.Scoring;

public sealed class AtomicRubricScorer
{
    public AtomicScoreResult Score(AtomicRubric rubric, AtomicEvidenceBatch batch)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentNullException.ThrowIfNull(batch);
        if (!string.Equals(rubric.Sha256, batch.RubricSha256, StringComparison.Ordinal))
            throw new InvalidDataException("Evidence batch belongs to a different rubric version.");

        return Score(rubric, batch.Judgments, batch.Fragments.Select(f => f.Id));
    }

    public AtomicScoreResult Score(AtomicRubric rubric, IReadOnlyList<AtomicEvidence> judgments,
        IEnumerable<string> availableEvidenceIds)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentNullException.ThrowIfNull(judgments);
        ArgumentNullException.ThrowIfNull(availableEvidenceIds);

        var items = rubric.Criteria.SelectMany(c => c.Items).ToDictionary(i => i.Id, StringComparer.Ordinal);
        var evidence = ValidateJudgments(items, judgments, availableEvidenceIds);
        var conflictingItems = FindSharedEvidence(items, evidence);
        var totalWeight = rubric.Criteria.Sum(c => c.Weight);
        var criteria = new List<AtomicCriterionScore>();
        double candidate = 0, unresolved = 0;

        foreach (var criterion in rubric.Criteria)
        {
            var criterionCredit = rubric.MaxScore * (criterion.Weight / totalWeight);
            var scores = criterion.Items.Select(item =>
            {
                var judgment = evidence[item.Id];
                var conflict = conflictingItems.Contains(item.Id);
                var state = conflict ? AtomicEvidenceState.InsufficientEvidence : judgment.State;
                return new AtomicItemScore(item, judgment, state,
                    criterionCredit * (item.Points / criterion.MaxScore),
                    conflict ? "shared_distinct_evidence" : null);
            }).ToArray();

            var confirmed = scores.Where(s => s.State == AtomicEvidenceState.Supported).ToArray();
            var uncertain = scores.Where(s => s.State == AtomicEvidenceState.InsufficientEvidence).ToArray();
            candidate += confirmed.Sum(s => s.EffectiveCredit);
            unresolved += uncertain.Sum(s => s.EffectiveCredit);
            criteria.Add(new AtomicCriterionScore(criterion.Id, criterion.MaxScore,
                confirmed.Sum(s => s.Item.Points), uncertain.Sum(s => s.Item.Points),
                Array.AsReadOnly(scores)));
        }

        // The rubric allows a tiny floating-point tolerance on point totals.
        // Clamp only rounding drift; never allocate credit to unknown requirements.
        candidate = Math.Min(candidate, rubric.MaxScore);
        unresolved = Math.Min(unresolved, rubric.MaxScore - candidate);
        return new AtomicScoreResult(rubric.Sha256, rubric.MaxScore, candidate, unresolved,
            candidate + unresolved, criteria.AsReadOnly());
    }

    private static Dictionary<string, AtomicEvidence> ValidateJudgments(
        IReadOnlyDictionary<string, AtomicRubricItem> items,
        IReadOnlyList<AtomicEvidence> judgments, IEnumerable<string> availableEvidenceIds)
    {
        var available = availableEvidenceIds.ToHashSet(StringComparer.Ordinal);
        var result = new Dictionary<string, AtomicEvidence>(StringComparer.Ordinal);
        foreach (var judgment in judgments)
        {
            if (judgment is null || string.IsNullOrWhiteSpace(judgment.ItemId) ||
                !items.ContainsKey(judgment.ItemId) || result.ContainsKey(judgment.ItemId))
                throw new InvalidDataException("Judgments must reference known, unique rubric item IDs.");

            if (judgment.State is not (AtomicEvidenceState.Supported or AtomicEvidenceState.Contradicted
                or AtomicEvidenceState.InsufficientEvidence) || string.IsNullOrWhiteSpace(judgment.Explanation) ||
                judgment.EvidenceIds is null)
                throw new InvalidDataException($"Invalid judgment for '{judgment.ItemId}'.");

            var ids = judgment.EvidenceIds.ToArray();
            if (ids.Any(id => string.IsNullOrWhiteSpace(id) || !available.Contains(id)) ||
                ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
                (ids.Length == 0 && judgment.State != AtomicEvidenceState.InsufficientEvidence))
                throw new InvalidDataException($"Invalid evidence references for '{judgment.ItemId}'.");

            // Snapshot mutable input collections so the returned trace is auditable.
            result.Add(judgment.ItemId, judgment with { EvidenceIds = Array.AsReadOnly(ids) });
        }

        if (result.Count != items.Count)
            throw new InvalidDataException("A judgment is required for every rubric item; use InsufficientEvidence explicitly.");
        return result;
    }

    private static HashSet<string> FindSharedEvidence(
        IReadOnlyDictionary<string, AtomicRubricItem> items,
        IReadOnlyDictionary<string, AtomicEvidence> evidence)
    {
        // Only opt-in groups require disjoint fragment IDs. This detects exact reuse,
        // not semantic duplicates or proof of distinct real-world entities.
        // Do not arbitrarily give shared credit to the first item in the input.
        return items.Values
            .Where(item => item.DistinctEvidenceGroup is not null &&
                           evidence[item.Id].State == AtomicEvidenceState.Supported)
            .SelectMany(item => evidence[item.Id].EvidenceIds.Select(id =>
                new { Group = item.DistinctEvidenceGroup, EvidenceId = id, ItemId = item.Id }))
            .GroupBy(x => (x.Group, x.EvidenceId))
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select(x => x.ItemId))
            .ToHashSet(StringComparer.Ordinal);
    }
}
