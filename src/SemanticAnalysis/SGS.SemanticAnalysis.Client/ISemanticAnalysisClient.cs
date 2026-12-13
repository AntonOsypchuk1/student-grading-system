using SemanticAnalysis.Service.Protos;

namespace SGS.SemanticAnalysis.Client;

public interface ISemanticAnalysisClient
{
    Task<EvaluateCriteriaResponse> EvaluateCriteriaAsync(EvaluateCriteriaRequest request,
        CancellationToken cancellationToken = default);

    Task<GenerateSummaryResponse> GenerateSummaryAsync(GenerateSummaryRequest request,
        CancellationToken cancellationToken = default);

    Task<EvaluateDocumentResponse> EvaluateDocumentAsync(EvaluateDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<AtomicDocumentResponse> EvaluateAtomicDocumentAsync(AtomicDocumentRequest request,
        CancellationToken cancellationToken = default);
}
