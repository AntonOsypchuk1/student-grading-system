using System.Text.Json;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Validation;

namespace SemanticAnalysis.Service.Evaluation.Verification;

public sealed class AtomicEvidenceVerifier(
    IStructuredPromptRunner prompts,
    AtomicRubricScorer scorer,
    CreditRiskEstimator riskEstimator,
    AdaptiveVerificationPolicy policy,
    ILogger<AtomicEvidenceVerifier> logger,
    IOptions<EvaluationInputSettings> options)
{
    public async Task<AtomicVerificationResult> VerifyAsync(string question, AtomicRubric rubric,
        AtomicEvidenceBatch initialBatch, bool partialExtraction,
        int maxUnits = AdaptiveVerificationPolicy.MaxUnits, CancellationToken cancellationToken = default,
        bool compactContext = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!EvaluationInputRules.IsValidText(question, options.Value.MaxQuestionCharacters))
        {
            throw new ArgumentException("A question within the service limits is required.", nameof(question));
        }

        // Validate the complete E1 result before spending another model invocation.
        var initialScore = scorer.Score(rubric, initialBatch, deferInvalidDistinctProofs: true);
        ValidateInitialContext(initialBatch);

        var initialRisk = riskEstimator.Assess(initialScore, partialExtraction);
        var auditScore = scorer.Score(rubric, initialBatch, applyDeterministicChecks: true, deferInvalidDistinctProofs: true);
        var schedulingRisk = riskEstimator.Assess(auditScore, partialExtraction);
        var selections = policy.Select(schedulingRisk, maxUnits, rubric);
        if (selections.Count == 0)
        {
            // Preserve deterministic abstention even when no verification requests are selected.
            bool changed = auditScore.Criteria.SelectMany(c => c.Items).Any(i => i.Issue is not null &&
                (i.Issue == VisualEvidenceReview.UnresolvedIssue ||
                 i.Issue.StartsWith(Checks.RouterOsForwardOrderCheck.IssuePrefix, StringComparison.Ordinal)));
            return new(initialBatch, initialScore, initialRisk, maxUnits, selections, AtomicVerificationStatus.Skipped,
                [], [], [], null, initialBatch, changed ? auditScore : initialScore, changed ? schedulingRisk : initialRisk);
        }

        var selectedIds = selections.Select(s => s.ItemId).ToHashSet(StringComparer.Ordinal);
        var verificationCriteria = SelectVerificationCriteria(rubric, selectedIds);
        // Use the scorer's validated judgment snapshots rather than mutable caller lists.
        var original = initialScore.Criteria.SelectMany(c => c.Items).Select(i => i.Judgment).ToArray();
        var context = VerificationContextSelector.Select(initialBatch, auditScore, verificationCriteria, selectedIds,
            compactContext);
        IReadOnlyList<AtomicEvidence> verification = [];
        string? failure = null;
        Dictionary<string, AtomicEvidence>? verifiedById = null;

        try
        {
            var output = await RequestVerificationAsync(question, verificationCriteria, selections, context,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (output.HadRetry)
            {
                throw new InvalidDataException("Atomic verification unexpectedly retried.");
            }

            verification = AtomicEvidenceProvider.ParseJudgments(output.Value, context.Fragments.Keys);
            // A complete selected set may include surplus context-item rows. They cannot
            // affect scoring. Preserve the original response in transport diagnostics.
            var contextIds = verificationCriteria.SelectMany(c => c.Items).Select(i => i.Id)
                .ToHashSet(StringComparer.Ordinal);
            if (verification.Select(v => v.ItemId).Distinct(StringComparer.Ordinal).Count() != verification.Count ||
                verification.Any(v => !contextIds.Contains(v.ItemId)))
            {
                throw new InvalidDataException("Verifier returned duplicate or unknown context item IDs.");
            }

            verification = verification.Where(v => selectedIds.Contains(v.ItemId)).ToArray();
            verifiedById = ValidateVerification(rubric, initialBatch, original, verification, selectedIds, context);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Do not turn a failed verification into an accepted first-pass judgment.
            // Record a stable reason without leaking provider payloads into the public trace.
            failure = ex switch
            {
                PromptOutputLimitException => "output_limit",
                JsonException => "invalid_json",
                InvalidDataException => "invalid_evidence",
                HttpRequestException => "http_error",
                OperationCanceledException => "timeout",
                _ => "verification_error"
            };
            logger.LogWarning("Atomic verification failed: {Reason} ({ErrorType})", failure, ex.GetType().Name);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var (finalJudgments, agreed, disputed) = MergeJudgments(initialScore, original, selectedIds, verifiedById,
            failure);

        var finalBatch = initialBatch with { Judgments = Array.AsReadOnly(finalJudgments) };
        var finalScore = scorer.Score(rubric, finalBatch, applyDeterministicChecks: true, deferInvalidDistinctProofs: true);
        // Citation-seeded agreement is weaker than an independent full-document recheck.
        // Keep its agreement in the trace but do not award the full-context risk discount.
        var finalRisk = riskEstimator.Assess(finalScore, partialExtraction,
            context.IsCompact ? null : agreed.ToHashSet(StringComparer.Ordinal));
        return new AtomicVerificationResult(initialBatch, initialScore, initialRisk, maxUnits, selections,
            failure is null ? AtomicVerificationStatus.Completed : AtomicVerificationStatus.Failed,
            verification, agreed.AsReadOnly(), disputed.AsReadOnly(), failure, finalBatch, finalScore, finalRisk)
        {
            VerificationContextMode = context.IsCompact ? "compact" : "full",
            VerificationContextReason = context.Reason,
            VerificationFragmentIds = context.Fragments.Keys.ToArray()
        };
    }

    private void ValidateInitialContext(AtomicEvidenceBatch initialBatch)
    {
        var fragments = initialBatch.Fragments.ToDictionary(f => f.Id, f => f.Text, StringComparer.Ordinal);
        if (fragments.Count == 0 || fragments.Any(f => string.IsNullOrWhiteSpace(f.Key) || string.IsNullOrWhiteSpace(f.Value)) ||
            fragments.Values.Sum(text => (long)text.Length) > options.Value.MaxDocumentCharacters)
        {
            throw new InvalidDataException("Invalid initial evidence context.");
        }
    }

    private static IReadOnlyList<AtomicRubricCriterion> SelectVerificationCriteria(AtomicRubric rubric,
        IReadOnlySet<string> selectedIds)
    {
        var selectedGroups = rubric.Criteria.SelectMany(c => c.Items)
            .Where(i => selectedIds.Contains(i.Id) && i.DistinctEvidenceGroup is not null)
            .Select(i => i.DistinctEvidenceGroup).ToHashSet(StringComparer.Ordinal);
        // Keep related criteria/groups for dependencies, not unrelated rubric text.
        return rubric.Criteria.Where(c => c.Items.Any(i => selectedIds.Contains(i.Id) ||
            (i.DistinctEvidenceGroup is not null && selectedGroups.Contains(i.DistinctEvidenceGroup)))).ToArray();
    }

    private Task<PromptOutput<AtomicRubricResponse>> RequestVerificationAsync(string question,
        IReadOnlyList<AtomicRubricCriterion> verificationCriteria, IReadOnlyList<VerificationSelection> selections,
        VerificationContext context, CancellationToken cancellationToken)
    {
        return prompts.RunAsync<AtomicRubricResponse>(
            context.IsCompact ? "VerifyAtomicRubricCompact" : "VerifyAtomicRubric", new
        {
            Question = question,
            // Request judgments only for selected IDs, with the relevant rubric context.
            // No E1 decisions or scores.
            Criteria = verificationCriteria.Select(c => new
            {
                c.Id,
                Items = c.Items.Select(i => new { i.Id, i.Requirement, i.EvidenceRule, i.DistinctEvidenceGroup })
            }),
            SelectedItemIds = selections.Select(s => s.ItemId).ToArray(),
            EvidenceFragments = context.Fragments
        }, cancellationToken);
    }

    private Dictionary<string, AtomicEvidence> ValidateVerification(AtomicRubric rubric,
        AtomicEvidenceBatch initialBatch, IReadOnlyList<AtomicEvidence> original,
        IReadOnlyList<AtomicEvidence> verification, IReadOnlySet<string> selectedIds, VerificationContext context)
    {
        if (verification.Count != selectedIds.Count ||
            verification.Select(v => v.ItemId).Distinct(StringComparer.Ordinal).Count() != selectedIds.Count ||
            verification.Any(v => !selectedIds.Contains(v.ItemId)))
        {
            throw new InvalidDataException("Verifier must return exactly the selected item IDs.");
        }

        // Validate against the actual request, not merely the complete original document.
        if (verification.Any(v => v.EvidenceIds.Any(id => !context.Fragments.ContainsKey(id)) ||
            (v.DistinctProof is { } proof && !context.Fragments.ContainsKey(proof.EvidenceId))))
        {
            throw new InvalidDataException("Verifier cited evidence outside its supplied context.");
        }

        var verifiedById = verification.ToDictionary(v => v.ItemId, StringComparer.Ordinal);
        // Reuse the scorer's complete-set contract, including evidence IDs and explanations.
        // This temporary result is validation only, never the final E2 score.
        var validationBatch = initialBatch with
        {
            Judgments = original.Select(j => verifiedById.GetValueOrDefault(j.ItemId) ?? j).ToArray()
        };
        var validated = scorer.Score(rubric, validationBatch, deferInvalidDistinctProofs: true);
        if (validated.Criteria.SelectMany(c => c.Items).Any(i =>
            selectedIds.Contains(i.Item.Id) && i.Issue == AtomicRubricScorer.InvalidDistinctProofIssue))
        {
            throw new InvalidDataException("Verifier supplied an invalid distinct proof.");
        }
        return verifiedById;
    }

    private static (AtomicEvidence[] Judgments, List<string> Agreed, List<string> Disputed) MergeJudgments(
        AtomicScoreResult initialScore, IReadOnlyList<AtomicEvidence> original, IReadOnlySet<string> selectedIds,
        IReadOnlyDictionary<string, AtomicEvidence>? verifiedById, string? failure)
    {
        // A removed duplicate must not make an unselected, previously unresolved item gain credit.
        // Only a complete, validated group recheck may replace the group's evidence allocation.
        var initialItems = initialScore.Criteria.SelectMany(c => c.Items).ToArray();
        var initialConflicts = initialItems.Where(i => i.Issue is "shared_distinct_evidence" or
                AtomicRubricScorer.InvalidDistinctProofIssue)
            .Select(i => i.Item.Id).ToHashSet(StringComparer.Ordinal);
        var repairedGroups = initialItems.Where(i => i.Item.DistinctEvidenceGroup is not null)
            .GroupBy(i => i.Item.DistinctEvidenceGroup)
            .Where(g => failure is null && g.Any(i => initialConflicts.Contains(i.Item.Id)) &&
                        g.All(i => selectedIds.Contains(i.Item.Id) &&
                            (i.Issue != AtomicRubricScorer.InvalidDistinctProofIssue ||
                             verifiedById![i.Item.Id].DistinctProof is not null)))
            .SelectMany(g => g.Select(i => i.Item.Id)).ToHashSet(StringComparer.Ordinal);
        var agreed = new List<string>();
        var disputed = new List<string>();
        var finalJudgments = original.Select(first =>
        {
            var merged = Fuse(first);
            return initialConflicts.Contains(first.ItemId) && !repairedGroups.Contains(first.ItemId) &&
                merged.State != AtomicEvidenceState.InsufficientEvidence
                ? Unresolved(merged, "Initial distinct-evidence conflict remains unresolved.")
                : merged;
        }).ToArray();

        return (finalJudgments, agreed, disputed);

        AtomicEvidence Fuse(AtomicEvidence first)
        {
            if (!selectedIds.Contains(first.ItemId))
            {
                return first;
            }

            if (failure is not null)
            {
                disputed.Add(first.ItemId);
                return Unresolved(first, "Verification failed; initial judgment remains unconfirmed.");
            }

            var second = verifiedById![first.ItemId];
            if (first.State == second.State)
            {
                agreed.Add(first.ItemId);
                // An agreed raw state in a complete group repair can use the verifier's refined
                // proof allocation. The final scorer still checks every pair of supported items.
                return repairedGroups.Contains(first.ItemId) ? second : first;
            }

            disputed.Add(first.ItemId);
            return Unresolved(first, "Initial and verifier judgments disagree; teacher review required.");
        }
    }

    private static AtomicEvidence Unresolved(AtomicEvidence first, string explanation) => first with
    {
        State = AtomicEvidenceState.InsufficientEvidence,
        DistinctProof = null,
        Explanation = explanation
    };
}
