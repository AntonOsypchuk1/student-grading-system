using System.Text.Json;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Prompts.Models;

namespace SemanticAnalysis.Service.Evaluation.Pipelines;

public sealed record AtomicPipelineResult(AtomicEvidenceBatch? InitialBatch, AtomicScoreResult? InitialScore,
    CreditRiskAssessment? InitialRisk, AtomicVerificationResult? Verification, string? Failure,
    double InitialLatencyMs, double VerificationLatencyMs);

// Separate from criterion-scoring IEvaluationPipeline: a pair shares one E1 batch, not two full evaluations.
public sealed class AdaptiveEvaluationPipeline(AtomicEvidenceProvider provider, AtomicRubricScorer scorer,
    CreditRiskEstimator risk, AtomicEvidenceVerifier verifier, ILogger<AdaptiveEvaluationPipeline> logger)
{
    public async Task<AtomicPipelineResult> EvaluateAsync(string question, string documentText, AtomicRubric rubric,
        bool partialExtraction, bool verify, CancellationToken token = default, bool compactVerificationContext = false)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        if (string.IsNullOrWhiteSpace(question) || question.Length > 10_000 ||
            string.IsNullOrWhiteSpace(documentText) || documentText.Length > 100_000 ||
            rubric.Criteria.Count > 50 || rubric.Criteria.Sum(c => c.Items.Count) > 100)
        {
            throw new ArgumentException("Invalid atomic evaluation input or size.");
        }

        token.ThrowIfCancellationRequested();
        AtomicEvidenceBatch? batch = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        AtomicScoreResult initial;
        CreditRiskAssessment initialRisk;
        try
        {
            batch = await provider.CollectAsync(question, documentText, rubric, token);
            initial = scorer.Score(rubric, batch);
            initialRisk = risk.Assess(initial, partialExtraction);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string failure = Failure(ex);
            logger.LogWarning("Initial atomic grading failed: {Reason} ({Type})", failure, ex.GetType().Name);
            return new(batch, null, null, null, failure, watch.Elapsed.TotalMilliseconds, 0);
        }
        double elapsed = watch.Elapsed.TotalMilliseconds;
        token.ThrowIfCancellationRequested();
        if (!verify)
        {
            return new(batch, initial, initialRisk, null, null, elapsed, 0);
        }

        watch.Restart();
        try
        {
            var result = await verifier.VerifyAsync(question, rubric, batch, partialExtraction, cancellationToken: token, compactContext: compactVerificationContext);
            return new(batch, initial, initialRisk, result, null, elapsed, watch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Preserve the valid E1 candidate; E2 must abstain if its pipeline cannot finish.
            string failure = Failure(ex);
            logger.LogWarning("Adaptive pipeline failed: {Reason} ({Type})", failure, ex.GetType().Name);
            return new(batch, initial, initialRisk, null, failure, elapsed, watch.Elapsed.TotalMilliseconds);
        }
    }

    private static string Failure(Exception ex) => ex switch
    {
        PromptOutputLimitException => "output_limit",
        JsonException => "invalid_json",
        InvalidDataException => "invalid_evidence",
        HttpRequestException => "http_error",
        OperationCanceledException => "timeout",
        _ => "evaluation_error"
    };
}
