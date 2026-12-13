using System.Security.Cryptography;
using System.Text;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Prompts.Transport;

namespace SemanticAnalysis.Service.Mappings;

internal static class AtomicDocumentMapper
{
    public static AtomicRubric ToRubric(AtomicRubricInput? input)
    {
        if (input is null)
        {
            throw new ArgumentException("Atomic rubric required.");
        }

        return new AtomicRubric(input.AssignmentId, input.Version, input.MaxScore,
            input.Criteria.Select(c => new AtomicRubricCriterion(c.Id, c.MaxScore, c.Weight,
                c.Items.Select(i => new AtomicRubricItem(i.Id, i.Points, i.Requirement, i.EvidenceRule,
                    i.Critical, string.IsNullOrEmpty(i.DistinctEvidenceGroup) ? null : i.DistinctEvidenceGroup,
                    string.IsNullOrEmpty(i.DeterministicCheck) ? null : i.DeterministicCheck)).ToArray())).ToArray());
    }

    public static AtomicDocumentResponse ToResponse(AtomicDocumentRequest request, AtomicRubric rubric,
        AtomicPipelineResult result, AtomicModelCalls calls)
    {
        uint? reviewBudget = request.HasCriterionReviewBudget ? request.CriterionReviewBudget : null;
        var response = new AtomicDocumentResponse
        {
            RubricSha256 = rubric.Sha256,
            ContextSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.DocumentText))).ToLowerInvariant(),
            Initial = Pass("llm-atomic-v2", rubric.MaxScore, result.InitialScore, result.InitialRisk,
                result.InitialLatencyMs, result.InitialScore is null ? result.Failure : null, reviewBudget),
            ModelCalls = { calls.Calls },
            VerificationStatus = request.Verify ? "failed" : "not_requested"
        };
        if (result.InitialBatch is { } batch)
        {
            response.Fragments.AddRange(batch.Fragments.Select(f => new AtomicFragment
            { Id = f.Id, Text = f.Text, StartOffset = f.StartOffset }));
            response.InitialJudgments.AddRange(batch.Judgments.Select(Judgment));
        }
        if (request.Verify)
        {
            var verification = result.Verification;
            response.Verified = Pass(request.CompactVerificationContext ? "adaptive-verified-compact-v1" : "adaptive-verified-v2", rubric.MaxScore, verification?.FinalScore,
                verification?.FinalRisk, result.InitialLatencyMs + result.VerificationLatencyMs,
                verification?.FailureReason ?? result.Failure, reviewBudget);
            response.VerificationLatencyMs = result.VerificationLatencyMs;
            if (verification is not null)
            {
                response.VerificationStatus = verification.Status.ToString().ToLowerInvariant();
                response.SelectedItems.AddRange(verification.Selections.Select(s => new AtomicSelection
                { ItemId = s.ItemId, Priority = s.Priority, Reason = s.Reason }));
                response.VerifierJudgments.AddRange(verification.VerifierJudgments.Select(Judgment));
                response.AgreedItemIds.AddRange(verification.AgreedItemIds);
                response.DisputedItemIds.AddRange(verification.DisputedItemIds);
                response.UnselectedItemIds.AddRange(verification.UnselectedItemIds);
                response.BudgetExhausted = verification.BudgetExhausted;
                response.VerificationInvocations = verification.VerificationInvocations;
                response.VerificationContextMode = verification.VerificationContextMode;
                response.VerificationContextReason = verification.VerificationContextReason;
                response.VerificationFragmentIds.AddRange(verification.VerificationFragmentIds);
            }
        }
        return response;
    }

    private static AtomicPassResult Pass(string method, double maxScore, AtomicScoreResult? score,
        CreditRiskAssessment? risk, double elapsed, string? failure, uint? reviewBudget)
    {
        var result = new AtomicPassResult
        {
            MethodVersion = method, MaxScore = maxScore, RequiresTeacherReview = true,
            RiskIndicator = risk?.Indicator ?? 1, LatencyMs = elapsed, Failure = failure ?? ""
        };
        if (score is null || risk is null)
        {
            return result;
        }

        result.EvidenceRiskIndicator = risk.EvidenceRiskIndicator;
        if (reviewBudget.HasValue && string.IsNullOrEmpty(failure))
        {
            result.CriterionReviewPlan = MapReviewPlan(CriterionReviewPolicy.Build(risk, reviewBudget.Value));
        }

        result.CandidateScore = score.CandidateScore;
        result.UnresolvedCredit = score.UnresolvedCredit;
        result.ConditionalUpperScore = score.ConditionalUpperScore;
        var risks = risk.Items.ToDictionary(i => i.ItemId, StringComparer.Ordinal);
        var criterionRisks = risk.Criteria.ToDictionary(c => c.CriterionId, StringComparer.Ordinal);
        result.Criteria.AddRange(score.Criteria.Select(c => new AtomicCriterionResult
        {
            Id = c.CriterionId, MaxScore = c.MaxScore, ConfirmedPoints = c.ConfirmedPoints, UnresolvedPoints = c.UnresolvedPoints,
            Risk = MapRisk(criterionRisks[c.CriterionId]),
            Items = { c.Items.Select(i => new AtomicItemResult
            {
                Judgment = Judgment(i.Judgment), EffectiveState = i.State.ToString(), EffectiveCredit = i.EffectiveCredit,
                Issue = i.Issue ?? "", Uncertainty = risks[i.Item.Id].Uncertainty,
                SemanticUncertainty = risks[i.Item.Id].SemanticUncertainty,
                ExtractionUncertainty = risks[i.Item.Id].ExtractionUncertainty,
                Factors = { risks[i.Item.Id].Factors }
            }) }
        }));
        return result;
    }

    private static AtomicCriterionReviewPlan MapReviewPlan(CriterionReviewPlan plan) => new()
    {
        PolicyVersion = CriterionReviewPolicy.Version,
        RequestedBudget = plan.RequestedBudget,
        RecommendedCount = plan.RecommendedCount,
        MandatoryCount = plan.MandatoryCount,
        BudgetExceeded = plan.BudgetExceeded,
        Decisions = { plan.Decisions.Select(d => new AtomicCriterionReviewDecision
        {
            CriterionId = d.CriterionId, Priority = d.Priority, Recommended = d.Recommended,
            Mandatory = d.Mandatory, Reason = d.Reason
        }) }
    };

    private static AtomicCriterionRisk MapRisk(CriterionRiskAssessment risk) => new()
    {
        Indicator = risk.Indicator,
        Contribution = risk.Contribution,
        EffectiveCredit = risk.EffectiveCredit,
        UnresolvedCredit = risk.UnresolvedCredit,
        MaximumItemUncertainty = risk.MaximumItemUncertainty,
        HasCriticalConflict = risk.HasCriticalConflict,
        DistinctProofGapFraction = risk.DistinctProofGapFraction,
        EvidenceRiskIndicator = risk.EvidenceRiskIndicator,
        EvidenceRiskContribution = risk.EvidenceRiskContribution,
        Factors = { risk.Factors }
    };

    private static AtomicItemJudgment Judgment(AtomicEvidence e)
    {
        var result = new AtomicItemJudgment
        {
            ItemId = e.ItemId ?? "", State = e.State.ToString(), Explanation = e.Explanation ?? "",
            EvidenceIds = { e.EvidenceIds.Select(id => id ?? "") }
        };
        if (e.DistinctProof is { } proof)
        {
            result.DistinctProof = new AtomicDistinctProof { EvidenceId = proof.EvidenceId ?? "", Text = proof.Text ?? "" };
        }

        return result;
    }
}
