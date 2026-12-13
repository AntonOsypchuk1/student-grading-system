using System.Text.Json;
using FluentValidation;
using Microsoft.SemanticKernel;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Validation;
using SGS.Grading;

namespace SemanticAnalysis.Service.Evaluation.Pipelines;

public sealed class OpenAnswerEvaluationPipeline(
    IEnumerable<IGradingEvidenceProvider> providers,
    IGradeFusionStrategy fusion,
    IRiskEstimator risk,
    ILogger<OpenAnswerEvaluationPipeline> logger,
    IValidator<EvaluationValidationInput> validator,
    string name = GradingStrategies.LegacyHybrid) : IEvaluationPipeline
{
    public string Name => name;

    public async Task<EvaluationResult> EvaluateAsync(EvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        var requiredSources = GradingStrategies.RequiredSources(Name);
        var input = new EvaluationValidationInput(request, requiredSources.Contains(GradingStrategies.LexicalSource));
        await validator.ValidateRequestAsync(input, cancellationToken);

        var batches = await CollectEvidenceAsync(request, requiredSources, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var failures = CollectFailures(batches, requiredSources);
        if (failures.Count > 0)
        {
            return new EvaluationResult(null, request.MaxScore, [], new RiskAssessment(1, true, failures), Name);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Grade(request, batches);
    }

    private async Task<List<EvidenceBatch>> CollectEvidenceAsync(EvaluationRequest request,
        IReadOnlyList<string> requiredSources, CancellationToken cancellationToken)
    {
        var batches = new List<EvidenceBatch>();
        foreach (var provider in providers.Where(p => requiredSources.Contains(p.Source)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var batch = await provider.CollectAsync(request, cancellationToken);
                ValidateBatch(request, provider, batch);
                batches.Add(batch);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Evidence provider {Provider} failed", provider.Source);
                batches.Add(new EvidenceBatch(provider.Source, [], "provider_failed:" + provider.Source));
                if (Name != GradingStrategies.LegacyHybrid)
                {
                    string reason = GetFailureReason(ex);
                    batches.Add(new EvidenceBatch(provider.Source, [], $"provider_reason:{provider.Source}:{reason}"));
                }
            }
        }

        return batches;
    }

    private static void ValidateBatch(EvaluationRequest request, IGradingEvidenceProvider provider, EvidenceBatch batch)
    {
        if (batch.Source != provider.Source
            || batch.Items.Count != request.Criteria.Count
            || request.Criteria.Any(c => batch.Items.Count(e => e.CriterionId == c.Id) != 1)
            || batch.Items.Any(e => e.Source != provider.Source || !double.IsFinite(e.NormalizedScore) ||
                                    e.NormalizedScore < 0 || e.NormalizedScore > 1))
        {
            throw new InvalidDataException("Invalid evidence batch.");
        }
    }

    private static string GetFailureReason(Exception ex) => ex switch
    {
        HttpOperationException { StatusCode: { } status } => $"http_{(int)status}",
        HttpRequestException { StatusCode: { } status } => $"http_{(int)status}",
        PromptOutputLimitException => "output_limit",
        JsonException => "invalid_json",
        InvalidDataException => "invalid_evidence",
        OperationCanceledException => "timeout",
        _ => "provider_error"
    };

    private static List<string> CollectFailures(IReadOnlyList<EvidenceBatch> batches,
        IReadOnlyList<string> requiredSources)
    {
        var failures = batches
            .Where(b => b.Failure is not null)
            .Select(b => b.Failure!)
            .ToList();

        foreach (string required in requiredSources)
        {
            if (batches.Count(b => b.Source == required && b.Failure is null) != 1)
            {
                failures.Add("required_evidence_unavailable:" + required);
            }
        }

        return failures;
    }

    private EvaluationResult Grade(EvaluationRequest request, IReadOnlyList<EvidenceBatch> batches)
    {
        var criteria = request.Criteria.Select(c =>
        {
            var evidence = batches
                .SelectMany(b => b.Items)
                .Where(e => e.CriterionId == c.Id)
                .ToList();

            return fusion.Fuse(c, evidence);
        }).ToList();

        double totalWeight = request.Criteria.Sum(c => c.Weight);
        double score = criteria.Zip(request.Criteria, (c, rubric) =>
                        c.NormalizedScore * (rubric.Weight / totalWeight)).Sum() * request.MaxScore;

        var assessment = Name == GradingStrategies.LegacyHybrid
            ? risk.Estimate(criteria)
            : AssessRisk(criteria, request.PartialExtraction);
        if (Name == GradingStrategies.PageEvidence &&
            criteria.Any(c => c.Evidence.Any(e => e.CitationIssues.Count > 0)))
        {
            assessment = new RiskAssessment(Math.Max(assessment.Indicator, 0.4), true,
                [.. assessment.Factors, "page_evidence_format_issue"]);
        }

        return new EvaluationResult(score, request.MaxScore, criteria, assessment, Name);
    }

    private RiskAssessment AssessRisk(IReadOnlyList<CriterionEvaluation> criteria, bool partialExtraction)
    {
        var result = GradingStrategies.Assess(Name, criteria.Select(c => new CriterionRisk(c.Disagreement,
            c.Evidence.Any(e => e.MissingRequiredConcepts.Count > 0),
            c.Evidence.Any(e => e.HadRetry))).ToArray(), partialExtraction);
        return new(result.Indicator, result.RequiresReview, result.Factors);
    }
}
