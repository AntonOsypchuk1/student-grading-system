using System.Text.Json;
using FluentValidation;
using Microsoft.SemanticKernel;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Validation;
using SGS.Grading;

namespace SemanticAnalysis.Service.Evaluation.Pipelines;

// E0 is a research baseline, not the production atomic grading algorithm.
public sealed class PageEvaluationPipeline(
    IGradingEvidenceProvider provider,
    ILogger<PageEvaluationPipeline> logger,
    IValidator<EvaluationValidationInput> validator)
{
    public async Task<EvaluationResult> EvaluateAsync(EvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Pipeline != GradingStrategies.PageEvidence)
        {
            throw new ArgumentException("Unsupported evaluation pipeline.");
        }

        await validator.ValidateRequestAsync(new EvaluationValidationInput(request, false), cancellationToken);
        EvidenceBatch batch;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            batch = await provider.CollectAsync(request, cancellationToken);
            ValidateBatch(request, batch);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Evidence provider {Provider} failed", provider.Source);
            cancellationToken.ThrowIfCancellationRequested();
            return Failed(request, ["provider_failed:" + provider.Source,
                $"provider_reason:{provider.Source}:{FailureReason(ex)}",
                "required_evidence_unavailable:" + provider.Source]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (batch.Failure is not null)
        {
            return Failed(request, [batch.Failure, "required_evidence_unavailable:" + provider.Source]);
        }

        var criteria = request.Criteria.Select(c =>
        {
            var evidence = batch.Items.Single(e => e.CriterionId == c.Id);
            return new CriterionEvaluation(c.Id, evidence.NormalizedScore, 1, 0, [evidence]);
        }).ToList();
        double totalWeight = request.Criteria.Sum(c => c.Weight);
        double score = criteria.Zip(request.Criteria, (c, rubric) =>
            c.NormalizedScore * (rubric.Weight / totalWeight)).Sum() * request.MaxScore;

        // Preserve the previous E0 risk floors and factor order. A page observation
        // is unverified; the baseline always requires teacher review.
        double indicator = 0.3;
        var factors = new List<string>();
        if (request.PartialExtraction)
        {
            indicator = 0.4;
            factors.Add("partial_extraction");
        }
        factors.Add("page_observations_unverified");
        if (criteria.Any(c => c.Evidence.Any(e => e.CitationIssues.Count > 0)))
        {
            indicator = Math.Max(indicator, 0.4);
            factors.Add("page_evidence_format_issue");
        }

        return new EvaluationResult(score, request.MaxScore, criteria,
            new RiskAssessment(indicator, true, factors), GradingStrategies.PageEvidence);
    }

    private static void ValidateBatch(EvaluationRequest request, EvidenceBatch batch)
    {
        if (batch.Source != GradingStrategies.PageSource || batch.Items.Count != request.Criteria.Count ||
            request.Criteria.Any(c => batch.Items.Count(e => e.CriterionId == c.Id) != 1) ||
            batch.Items.Any(e => e.Source != GradingStrategies.PageSource || !double.IsFinite(e.NormalizedScore) ||
                e.NormalizedScore < 0 || e.NormalizedScore > 1))
        {
            throw new InvalidDataException("Invalid evidence batch.");
        }
    }

    private static EvaluationResult Failed(EvaluationRequest request, IReadOnlyList<string> factors) =>
        new(null, request.MaxScore, [], new RiskAssessment(1, true, factors), GradingStrategies.PageEvidence);

    private static string FailureReason(Exception ex) => ex switch
    {
        HttpOperationException { StatusCode: { } status } => $"http_{(int)status}",
        HttpRequestException { StatusCode: { } status } => $"http_{(int)status}",
        PromptOutputLimitException => "output_limit",
        JsonException => "invalid_json",
        InvalidDataException => "invalid_evidence",
        OperationCanceledException => "timeout",
        _ => "provider_error"
    };
}
