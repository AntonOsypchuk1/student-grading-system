using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.DocumentProcessing.Client;

public sealed class DocumentProcessingClient(DocumentProcessingRpc.DocumentProcessingRpcClient client)
    : IDocumentProcessingClient
{
    public async Task<StoredDocument> UploadAsync(Guid requestId, string fileName, Stream source,
        CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("An upload request ID is required.", nameof(requestId));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
        {
            throw new ArgumentException("The upload stream must be readable.", nameof(source));
        }

        var cancellationToken = options.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        using var call = client.Upload(options);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await call.RequestStream.WriteAsync(new UploadDocumentFrame
        {
            Header = new UploadDocumentHeader { RequestId = requestId.ToString("N"), FileName = fileName }
        });

        byte[] buffer = new byte[DocumentTransferLimits.MaxChunkBytes];
        long total = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                break;
            }
            total += read;
            if (total > DocumentTransferLimits.MaxDocumentBytes)
            {
                throw new InvalidDataException("Document exceeds the 32 MiB transfer limit.");
            }
            hash.AppendData(buffer, 0, read);
            cancellationToken.ThrowIfCancellationRequested();
            await call.RequestStream.WriteAsync(new UploadDocumentFrame { Data = ByteString.CopyFrom(buffer, 0, read) });
        }
        if (total == 0)
        {
            throw new InvalidDataException("Empty document is not supported.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        await call.RequestStream.CompleteAsync();
        var stored = await call.ResponseAsync;
        ValidateMetadata(stored);
        ValidateIntegrity(stored, total, hash);
        return stored;
    }

    public async Task<StoredDocument> DownloadAsync(string storageId, Stream destination, CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageId);
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The download stream must be writable.", nameof(destination));
        }

        var cancellationToken = options.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        using var call = client.Download(new DownloadDocumentRequest { StorageId = storageId }, options);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var reader = call.ResponseStream;
        if (!await reader.MoveNext(cancellationToken) || reader.Current.Document is not { } document)
        {
            throw new InvalidDataException("Document metadata must be the first download frame.");
        }
        ValidateMetadata(document);
        if (!string.Equals(storageId, document.StorageId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Downloaded storage ID does not match the requested document.");
        }

        long total = 0;
        while (await reader.MoveNext(cancellationToken))
        {
            var frame = reader.Current;
            if (frame.PayloadCase != DownloadDocumentFrame.PayloadOneofCase.Data ||
                frame.Data.Length == 0 || frame.Data.Length > DocumentTransferLimits.MaxChunkBytes)
            {
                throw new InvalidDataException("Invalid document data frame.");
            }
            total += frame.Data.Length;
            if (total > document.SizeBytes)
            {
                throw new InvalidDataException("Download exceeds the declared document size.");
            }
            hash.AppendData(frame.Data.Span);
            await destination.WriteAsync(frame.Data.Memory, cancellationToken);
        }

        ValidateIntegrity(document, total, hash);
        return document;
    }

    public async Task<DeleteDocumentResponse> DeleteAsync(string storageId, CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageId);
        using var call = client.DeleteAsync(new DeleteDocumentRequest { StorageId = storageId }, options);
        return await call.ResponseAsync;
    }

    public async Task<ExtractionSnapshot> ExtractAsync(ExtractDocumentRequest request, CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        ArgumentNullException.ThrowIfNull(request);
        using var call = client.ExtractAsync(request, options);
        return await call.ResponseAsync;
    }

    public async Task<ExtractionSnapshot> GetExtractionAsync(GetExtractionRequest request, CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        ArgumentNullException.ThrowIfNull(request);
        using var call = client.GetExtractionAsync(request, options);
        return await call.ResponseAsync;
    }

    public async Task<ExtractLegacyTextResponse> ExtractLegacyTextAsync(string storageId, CallOptions options = default)
    {
        options = WithDefaultDeadline(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageId);
        using var call = client.ExtractLegacyTextAsync(new ExtractLegacyTextRequest { StorageId = storageId }, options);
        var response = await call.ResponseAsync;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(response.Text)));
        if (!string.Equals(response.StorageId, storageId, StringComparison.Ordinal) ||
            response.SourceSha256.Length != 64 || !response.SourceSha256.All(Uri.IsHexDigit) ||
            !string.Equals(hash, response.TextSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Legacy text response failed its identity or integrity check.");
        }
        return response;
    }

    private static CallOptions WithDefaultDeadline(CallOptions options) =>
        options.Deadline.HasValue ? options : options.WithDeadline(DateTime.UtcNow.AddMinutes(5));

    private static void ValidateMetadata(StoredDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.StorageId) || string.IsNullOrWhiteSpace(document.FileName) ||
            document.SizeBytes <= 0 || document.SizeBytes > DocumentTransferLimits.MaxDocumentBytes ||
            document.Sha256.Length != 64 || !document.Sha256.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Invalid stored document metadata.");
        }
    }

    private static void ValidateIntegrity(StoredDocument document, long total, IncrementalHash hash)
    {
        string actualHash = Convert.ToHexString(hash.GetHashAndReset());
        if (document.SizeBytes != total || !string.Equals(document.Sha256, actualHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Document size or SHA-256 does not match the transferred bytes.");
        }
    }
}
