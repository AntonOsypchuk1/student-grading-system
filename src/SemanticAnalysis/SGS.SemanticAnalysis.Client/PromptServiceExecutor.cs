using Microsoft.Extensions.Logging;
using SGS.SemanticAnalysis.Client.Mappings;
using Contracts = SemanticAnalysis.Service.Protos;
using DomainRequests = SGS.Domain.Structures.PromptRequests;
using DomainResponses = SGS.Domain.Structures.PromptResponses;

namespace SGS.SemanticAnalysis.Client;

public class PromptServiceExecutor(
    Contracts.SemanticAnalysisService.SemanticAnalysisServiceClient client,
    ILogger<PromptServiceExecutor> logger)
    : IPromptServiceExecutor
{
    public async Task<TResult?> ExecuteAsync<TRequest, TResult>(
        TRequest request,
        CancellationToken cancellationToken = default)
    {
        return request switch
        {
            DomainRequests.EvaluateCriteriaRequest criteriaRequest =>
                (TResult?)(object)await ExecuteEvaluateCriteriaAsync(criteriaRequest.ToGrpc(), cancellationToken),

            DomainRequests.GenerateSummaryRequest summaryRequest =>
                (TResult?)(object)await ExecuteGenerateSummaryAsync(summaryRequest.ToGrpc(), cancellationToken),

            Contracts.EvaluateCriteriaRequest criteriaRequest =>
                (TResult?)(object)await ExecuteEvaluateCriteriaAsync(criteriaRequest, cancellationToken),

            Contracts.GenerateSummaryRequest summaryRequest =>
                (TResult?)(object)await ExecuteGenerateSummaryAsync(summaryRequest, cancellationToken),

            _ => throw new NotSupportedException($"Request type {typeof(TRequest).Name} is not supported via gRPC.")
        };
    }

    private async Task<DomainResponses.EvaluateCriteriaResponse> ExecuteEvaluateCriteriaAsync(
        Contracts.EvaluateCriteriaRequest request,
        CancellationToken cancellationToken)
    {
        var response = await client.EvaluateCriteriaAsync(request, cancellationToken: cancellationToken);
        return response.ToDomain();
    }

    private async Task<DomainResponses.GenerateSummaryResponse> ExecuteGenerateSummaryAsync(
        Contracts.GenerateSummaryRequest request,
        CancellationToken cancellationToken)
    {
        var response = await client.GenerateSummaryAsync(request, cancellationToken: cancellationToken);
        return response.ToDomain();
    }
}
