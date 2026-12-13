using Grpc.Core;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.DocumentProcessing.Client;

public interface IDocumentProcessingClient
{
    Task<StoredDocument> UploadAsync(Guid requestId, string fileName, Stream source, CallOptions options = default);

    // The caller owns the streams and must discard partial output if a download fails.
    Task<StoredDocument> DownloadAsync(string storageId, Stream destination, CallOptions options = default);

    Task<DeleteDocumentResponse> DeleteAsync(string storageId, CallOptions options = default);
    Task<ExtractionSnapshot> ExtractAsync(ExtractDocumentRequest request, CallOptions options = default);
    Task<ExtractionSnapshot> GetExtractionAsync(GetExtractionRequest request, CallOptions options = default);
    Task<ExtractLegacyTextResponse> ExtractLegacyTextAsync(string storageId, CallOptions options = default);
}
