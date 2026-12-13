using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification.Checks;
using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Scoring;

public sealed class AtomicRubricScorer
{
    public const string InvalidDistinctProofIssue = "invalid_distinct_proof";

    public AtomicScoreResult Score(AtomicRubric rubric, AtomicEvidenceBatch batch, bool applyDeterministicChecks = false,
        bool deferInvalidDistinctProofs = false)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentNullException.ThrowIfNull(batch);
        if (!string.Equals(rubric.Sha256, batch.RubricSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Evidence batch belongs to a different rubric version.");
        }

        return ScoreCore(rubric, batch.Judgments, batch.Fragments.Select(f => f.Id),
            batch.Fragments, applyDeterministicChecks, deferInvalidDistinctProofs);
    }

    public AtomicScoreResult Score(AtomicRubric rubric, IReadOnlyList<AtomicEvidence> judgments,
        IEnumerable<string> availableEvidenceIds) => ScoreCore(rubric, judgments, availableEvidenceIds, null, false, false);

    private static AtomicScoreResult ScoreCore(AtomicRubric rubric, IReadOnlyList<AtomicEvidence> judgments,
        IEnumerable<string> availableEvidenceIds, IReadOnlyList<EvidenceFragment>? fragments, bool applyDeterministicChecks,
        bool deferInvalidDistinctProofs)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentNullException.ThrowIfNull(judgments);
        ArgumentNullException.ThrowIfNull(availableEvidenceIds);

        var items = rubric.Criteria.SelectMany(c => c.Items).ToDictionary(i => i.Id, StringComparer.Ordinal);
        var evidence = ValidateJudgments(items, judgments, availableEvidenceIds);
        var invalidProofs = new HashSet<string>(StringComparer.Ordinal);
        var proofs = ValidateProofs(items, evidence, fragments, deferInvalidDistinctProofs, invalidProofs);
        var conflictingItems = FindSharedEvidence(items, evidence, proofs);
        var visualReview = new VisualEvidenceReview(fragments);
        string? forwardConflict = applyDeterministicChecks && fragments is not null &&
                                  items.Values.Any(i => i.DeterministicCheck == "routeros-forward-shadowing-v1")
            ? RouterOsForwardOrderCheck.FindConflict(fragments) : null;
        double totalWeight = rubric.Criteria.Sum(c => c.Weight);
        var criteria = new List<AtomicCriterionScore>();
        double candidate = 0, unresolved = 0;

        foreach (var criterion in rubric.Criteria)
        {
            double criterionCredit = rubric.MaxScore * (criterion.Weight / totalWeight);
            var scores = criterion.Items.Select(item =>
            {
                var judgment = evidence[item.Id];
                string? issue = invalidProofs.Contains(item.Id) ? InvalidDistinctProofIssue :
                    conflictingItems.Contains(item.Id) ? "shared_distinct_evidence" : null;
                if (item.DeterministicCheck == "routeros-forward-shadowing-v1" && forwardConflict is not null)
                {
                    issue = forwardConflict;
                }

                var visual = visualReview.Assess(judgment.EvidenceIds);
                if (applyDeterministicChecks && visual.OnlyUnresolvedVisual && judgment.State != AtomicEvidenceState.InsufficientEvidence)
                {
                    issue ??= VisualEvidenceReview.UnresolvedIssue;
                }

                var state = issue is not null ? AtomicEvidenceState.InsufficientEvidence : judgment.State;
                return new AtomicItemScore(item, judgment, state,
                    criterionCredit * (item.Points / criterion.MaxScore),
                    issue)
                {
                    VisualReviewReason = visual.Reason
                };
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
            {
                throw new InvalidDataException("Judgments must reference known, unique rubric item IDs.");
            }

            if (judgment.State is not (AtomicEvidenceState.Supported or AtomicEvidenceState.Contradicted
                    or AtomicEvidenceState.InsufficientEvidence) || string.IsNullOrWhiteSpace(judgment.Explanation) ||
                judgment.EvidenceIds is null)
            {
                throw new InvalidDataException($"Invalid judgment for '{judgment.ItemId}'.");
            }

            string[] ids = judgment.EvidenceIds.ToArray();
            if (ids.Any(id => string.IsNullOrWhiteSpace(id) || !available.Contains(id)) ||
                ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
                (ids.Length == 0 && judgment.State != AtomicEvidenceState.InsufficientEvidence))
            {
                throw new InvalidDataException($"Invalid evidence references for '{judgment.ItemId}'.");
            }

            // Snapshot mutable input collections so the returned trace is auditable.
            result.Add(judgment.ItemId, judgment with { EvidenceIds = Array.AsReadOnly(ids) });
        }

        if (result.Count != items.Count)
        {
            throw new InvalidDataException("A judgment is required for every rubric item; use InsufficientEvidence explicitly.");
        }

        return result;
    }

    private sealed record ProofSpan(string FragmentId, int Start, int End, string Text);

    private static Dictionary<string, ProofSpan> ValidateProofs(
        IReadOnlyDictionary<string, AtomicRubricItem> items,
        IReadOnlyDictionary<string, AtomicEvidence> evidence, IReadOnlyList<EvidenceFragment>? fragments,
        bool deferInvalidDistinctProofs, HashSet<string> invalidProofs)
    {
        var byId = fragments?.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var proofs = new Dictionary<string, ProofSpan>(StringComparer.Ordinal);
        foreach (var judgment in evidence.Values.Where(j => j.DistinctProof is not null))
        {
            var proof = judgment.DistinctProof!;
            if (items[judgment.ItemId].DistinctEvidenceGroup is null || judgment.State != AtomicEvidenceState.Supported ||
                string.IsNullOrWhiteSpace(proof.Text) || string.IsNullOrWhiteSpace(proof.EvidenceId) ||
                !judgment.EvidenceIds.Contains(proof.EvidenceId, StringComparer.Ordinal) || byId is null ||
                !byId.TryGetValue(proof.EvidenceId, out var fragment))
            {
                throw new InvalidDataException($"Invalid distinct proof for '{judgment.ItemId}'.");
            }

            int start = fragment.Text.IndexOf(proof.Text, StringComparison.Ordinal);
            if (start < 0 || fragment.Text.IndexOf(proof.Text, start + 1, StringComparison.Ordinal) >= 0)
            {
                if (deferInvalidDistinctProofs)
                {
                    // Preserve the raw judgment and its citations for conflict detection and review.
                    invalidProofs.Add(judgment.ItemId);
                    continue;
                }

                throw new InvalidDataException($"Distinct proof must be a unique exact substring for '{judgment.ItemId}'.");
            }

            proofs.Add(judgment.ItemId, new(proof.EvidenceId, start, start + proof.Text.Length, proof.Text));
        }
        return proofs;
    }

    private static HashSet<string> FindSharedEvidence(
        IReadOnlyDictionary<string, AtomicRubricItem> items,
        IReadOnlyDictionary<string, AtomicEvidence> evidence,
        IReadOnlyDictionary<string, ProofSpan> proofs)
    {
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in items.Values.Where(i => i.DistinctEvidenceGroup is not null &&
                     evidence[i.Id].State == AtomicEvidenceState.Supported).GroupBy(i => i.DistinctEvidenceGroup))
        {
            var members = group.ToArray();
            for (int a = 0; a < members.Length; a++)
            for (int b = a + 1; b < members.Length; b++)
            {
                string first = members[a].Id;
                string second = members[b].Id;
                // Context can overlap if both have different, non-overlapping exact proof spans.
                // Different spans still do not prove distinct real-world events; review remains required.
                bool conflict = proofs.TryGetValue(first, out var p) && proofs.TryGetValue(second, out var q)
                    ? string.Equals(p.Text.Trim(), q.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
                      (p.FragmentId == q.FragmentId && p.Start < q.End && q.Start < p.End)
                    : evidence[first].EvidenceIds.Intersect(evidence[second].EvidenceIds, StringComparer.Ordinal).Any();
                if (!conflict)
                {
                    continue;
                }

                conflicts.Add(first);
                conflicts.Add(second);
            }
        }
        return conflicts;
    }
}
