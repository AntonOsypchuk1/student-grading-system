using SemanticAnalysis.Service.Protos;

namespace SGS.SemanticAnalysis.Client;

public interface ISemanticAnalysisClient
{
    Task<EvaluateDocumentResponse> EvaluateDocumentAsync(EvaluateDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<AtomicDocumentResponse> EvaluateAtomicDocumentAsync(AtomicDocumentRequest request,
        CancellationToken cancellationToken = default);
}
