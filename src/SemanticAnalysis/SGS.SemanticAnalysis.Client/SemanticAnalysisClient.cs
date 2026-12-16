using SemanticAnalysis.Service.Protos;

namespace SGS.SemanticAnalysis.Client;

public sealed class SemanticAnalysisClient(SemanticAnalysisService.SemanticAnalysisServiceClient client)
    : ISemanticAnalysisClient
{
    public async Task<EvaluateDocumentResponse> EvaluateDocumentAsync(EvaluateDocumentRequest request,
        CancellationToken cancellationToken = default) =>
        await client.EvaluateDocumentAsync(request, cancellationToken: cancellationToken);

    public async Task<AtomicDocumentResponse> EvaluateAtomicDocumentAsync(AtomicDocumentRequest request,
        CancellationToken cancellationToken = default) =>
        await client.EvaluateAtomicDocumentAsync(request, cancellationToken: cancellationToken);
}
