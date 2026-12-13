using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Grpc.Core;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.IntegrationTests.Storage;

// Only the transport boundary is replaced in Academic controller tests. Real gRPC,
// disk persistence and extraction parity are covered by SGS.DocumentProcessingTests.
internal sealed class InMemoryDocumentProcessingClient : IDocumentProcessingClient
{
    private readonly ConcurrentDictionary<string, (StoredDocument Metadata, byte[] Bytes)> _documents = new();

    public async Task<StoredDocument> UploadAsync(Guid requestId, string fileName, Stream source, CallOptions options = default)
    {
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, options.CancellationToken);
        byte[] bytes = buffer.ToArray();
        string id = Hash(Encoding.UTF8.GetBytes(requestId.ToString("N")));
        var metadata = new StoredDocument { StorageId = id, FileName = fileName, SizeBytes = bytes.Length, Sha256 = Hash(bytes) };
        var stored = _documents.GetOrAdd(id, (metadata, bytes));
        if (!stored.Metadata.Equals(metadata))
        {
            throw new RpcException(new Status(StatusCode.AlreadyExists, "Conflicting upload."));
        }
        return stored.Metadata.Clone();
    }

    public async Task<StoredDocument> DownloadAsync(string storageId, Stream destination, CallOptions options = default)
    {
        var stored = Find(storageId);
        await destination.WriteAsync(stored.Bytes.AsMemory(), options.CancellationToken);
        return stored.Metadata.Clone();
    }

    public Task<DeleteDocumentResponse> DeleteAsync(string storageId, CallOptions options = default)
    {
        options.CancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new DeleteDocumentResponse { Deleted = _documents.TryRemove(storageId, out _) });
    }

    public Task<ExtractLegacyTextResponse> ExtractLegacyTextAsync(string storageId, CallOptions options = default)
    {
        options.CancellationToken.ThrowIfCancellationRequested();
        var stored = Find(storageId);
        const string text = "test-only extracted text";
        return Task.FromResult(new ExtractLegacyTextResponse
        {
            StorageId = storageId, SourceSha256 = stored.Metadata.Sha256, Text = text,
            TextSha256 = Hash(Encoding.UTF8.GetBytes(text))
        });
    }

    public Task<ExtractionSnapshot> ExtractAsync(ExtractDocumentRequest request, CallOptions options = default) =>
        throw new NotSupportedException("Structured grading is not used by the legacy Academic workflow.");

    public Task<ExtractionSnapshot> GetExtractionAsync(GetExtractionRequest request, CallOptions options = default) =>
        throw new NotSupportedException("Structured grading is not used by the legacy Academic workflow.");

    private (StoredDocument Metadata, byte[] Bytes) Find(string id) => _documents.TryGetValue(id, out var stored)
        ? stored : throw new RpcException(new Status(StatusCode.NotFound, "Test document not found."));

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
