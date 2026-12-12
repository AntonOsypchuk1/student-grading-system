using FluentValidation;
using Grpc.Core;
using SemanticAnalysis.Service.Evaluation;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Mappings;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Validation;
using Microsoft.Extensions.Options;

namespace SemanticAnalysis.Service.Services;

public sealed class SemanticAnalysisService(
    EvaluationDispatcher dispatcher,
    IStructuredPromptRunner prompts,
    LlmRubricEvidenceProvider rubricProvider,
    ILogger<SemanticAnalysisService> logger,
    PageModelCall pageModelCall,
    AdaptiveEvaluationPipeline atomicPipeline,
    AtomicModelCalls atomicCalls,
    IOptions<SemanticKernelSettings> modelSettings,
    IValidator<EvaluateCriteriaRequest> criteriaValidator,
    IValidator<GenerateSummaryRequest> summaryValidator)
    : Protos.SemanticAnalysisService.SemanticAnalysisServiceBase
{
    public override Task<AtomicDocumentResponse> EvaluateAtomicDocument(AtomicDocumentRequest request, ServerCallContext context)
        => HandleAsync(async () =>
        {
            var rubric = AtomicDocumentMapper.ToRubric(request.Rubric);
            atomicCalls.Configure(request.ExpectedModel, request.ExpectedProvider, request.ExpectedMaxTokens, modelSettings.Value);
            var result = await atomicPipeline.EvaluateAsync(request.Question, request.DocumentText, rubric,
                request.PartialExtraction, request.Verify, context.CancellationToken, request.CompactVerificationContext);
            return AtomicDocumentMapper.ToResponse(request, rubric, result, atomicCalls);
        }, context);

    public override Task<EvaluateDocumentResponse> EvaluateDocument(EvaluateDocumentRequest request, ServerCallContext context)
        => HandleAsync(async () =>
        {
            var input = request.ToEvaluationRequest();
            var result = await dispatcher.EvaluateAsync(input, context.CancellationToken);
            return result.ToResponse(pageModelCall.Value);
        }, context);

    // Compatibility adapters: the current SGS backend still consumes these RPCs.
    public override Task<EvaluateCriteriaResponse> EvaluateCriteria(EvaluateCriteriaRequest request, ServerCallContext context)
        => HandleAsync(async () =>
        {
            await criteriaValidator.ValidateRequestAsync(request, context.CancellationToken);

            var input = request.ToEvaluationRequest();
            var evidence = await rubricProvider.CollectAsync(input, context.CancellationToken);
            return evidence.ToResponse(request);
        }, context);

    public override Task<GenerateSummaryResponse> GenerateSummary(GenerateSummaryRequest request, ServerCallContext context)
        => HandleAsync(async () =>
        {
            await summaryValidator.ValidateRequestAsync(request, context.CancellationToken);

            var output = await prompts.RunAsync<SummaryOutput>(
                "GenerateSummary",
                new { request.EvaluationResult, request.Score, request.MaxScore },
                context.CancellationToken);

            if (string.IsNullOrWhiteSpace(output.Value.Summary)
                || output.Value.Strengths is null
                || output.Value.Improvements is null
                || output.Value.Strengths.Any(x => x is null)
                || output.Value.Improvements.Any(x => x is null))
            {
                throw new InvalidDataException("Invalid summary output.");
            }

            return output.Value.ToResponse();
        }, context);

    private async Task<T> HandleAsync<T>(Func<Task<T>> action, ServerCallContext context)
    {
        try
        {
            return await action();
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, "Evaluation cancelled."));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Semantic operation failed");
            throw new RpcException(new Status(StatusCode.Internal, "Semantic operation failed."));
        }
    }
}

