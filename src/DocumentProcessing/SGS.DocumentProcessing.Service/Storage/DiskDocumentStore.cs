using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Service.Storage;

// A single service process owns this private volume. Callers hold the operation
// lease across storage and extraction so delete, replay and publication cannot race.
public sealed class DiskDocumentStore : IDisposable
{
    private const int MaxPrivateSnapshotBytes = 64 * 1024 * 1024;
    private readonly string _documents;
    private readonly string _staging;
    private readonly FileStream _writerLock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger<DiskDocumentStore> _logger;

    public DiskDocumentStore(IConfiguration configuration, ILogger<DiskDocumentStore> logger)
    {
        _logger = logger;
        string? root = configuration["DocumentStorage:RootPath"];
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            throw new InvalidOperationException("DocumentStorage:RootPath must be an absolute private directory.");
        }
        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root);
        _writerLock = new FileStream(Path.Combine(root, ".writer.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            _documents = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
            _staging = Directory.CreateDirectory(Path.Combine(root, "staging")).FullName;
            foreach (string directory in Directory.EnumerateDirectories(_staging))
            {
                if (Guid.TryParseExact(Path.GetFileName(directory), "N", out _))
                {
                    Cleanup(directory);
                }
            }
        }
        catch
        {
            _writerLock.Dispose();
            throw;
        }
    }

    public IDisposable Enter(CancellationToken cancellationToken)
    {
        if (!_gate.Wait(0, cancellationToken))
        {
            throw Error(StatusCode.ResourceExhausted, "Document service is busy; retry later.");
        }
        return new OperationLease(_gate);
    }

    public async Task<StoredDocument> UploadAsync(IAsyncStreamReader<UploadDocumentFrame> frames,
        CancellationToken cancellationToken)
    {
        if (!await frames.MoveNext(cancellationToken) || frames.Current.Header is not { } header ||
            !Guid.TryParseExact(header.RequestId, "N", out Guid requestId) || requestId == Guid.Empty ||
            !IsSafeFileName(header.FileName))
        {
            throw Error(StatusCode.InvalidArgument, "A valid upload header is required first.");
        }
        // Stable, service-derived opaque ID; no second request-ID index to commit.
        string storageId = HashText("sgs-document-upload-v1:" + requestId.ToString("N"));
        string target = DocumentPath(storageId);
        string staging = NewStagingDirectory();
        try
        {
            long size = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = OpenNew(Path.Combine(staging, "original.bin")))
            {
                while (await frames.MoveNext(cancellationToken))
                {
                    var frame = frames.Current;
                    if (frame.PayloadCase != UploadDocumentFrame.PayloadOneofCase.Data ||
                        frame.Data.Length is <= 0 or > DocumentTransferLimits.MaxChunkBytes)
                    {
                        throw Error(StatusCode.InvalidArgument, "Invalid upload data frame.");
                    }
                    size += frame.Data.Length;
                    if (size > DocumentTransferLimits.MaxDocumentBytes)
                    {
                        throw Error(StatusCode.ResourceExhausted, "Document exceeds the transfer limit.");
                    }
                    hash.AppendData(frame.Data.Span);
                    await output.WriteAsync(frame.Data.Memory, cancellationToken);
                }
                if (size == 0)
                {
                    throw Error(StatusCode.InvalidArgument, "Empty document is not supported.");
                }
                output.Flush(flushToDisk: true);
            }

            var metadata = new StoredDocument
            {
                StorageId = storageId, FileName = header.FileName, SizeBytes = size,
                Sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()
            };
            if (Directory.Exists(target))
            {
                var existing = await ReadMetadataAsync(storageId, cancellationToken);
                if (!existing.Equals(metadata))
                {
                    throw Error(StatusCode.AlreadyExists, "Upload request ID was already used for different content or name.");
                }
                await using var verified = await OpenVerifiedAsync(existing, cancellationToken);
                return existing;
            }
            await WriteBytesAsync(Path.Combine(staging, "metadata.pb"), metadata.ToByteArray(), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
            return metadata;
        }
        finally
        {
            Cleanup(staging);
        }
    }

    public async Task<StoredDocument> ReadMetadataAsync(string storageId, CancellationToken cancellationToken)
    {
        string directory = DocumentPath(storageId);
        if (!Directory.Exists(directory))
        {
            throw Error(StatusCode.NotFound, "Document not found.");
        }
        var metadata = await ReadMessageAsync(Path.Combine(directory, "metadata.pb"),
            StoredDocument.Parser, DocumentTransferLimits.MaxFrameMessageBytes, cancellationToken);
        if (metadata.StorageId != storageId || !IsSafeFileName(metadata.FileName) ||
            metadata.SizeBytes is <= 0 or > DocumentTransferLimits.MaxDocumentBytes || !IsHash(metadata.Sha256))
        {
            throw Error(StatusCode.DataLoss, "Stored document metadata is invalid.");
        }
        return metadata;
    }

    public async Task<FileStream> OpenVerifiedAsync(StoredDocument metadata, CancellationToken cancellationToken)
    {
        string path = Path.Combine(DocumentPath(metadata.StorageId), "original.bin");
        if (!File.Exists(path))
        {
            throw Error(StatusCode.DataLoss, "Stored document bytes are missing.");
        }
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            DocumentTransferLimits.MaxChunkBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (stream.Length != metadata.SizeBytes ||
                !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)),
                    metadata.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw Error(StatusCode.DataLoss, "Stored document integrity check failed.");
            }
            stream.Position = 0;
            return stream;
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    public bool Delete(string storageId, CancellationToken cancellationToken)
    {
        string directory = DocumentPath(storageId);
        if (!Directory.Exists(directory))
        {
            return false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        string trash = Path.Combine(_staging, Guid.NewGuid().ToString("N"));
        Directory.Move(directory, trash);
        Cleanup(trash);
        return true;
    }

    public async Task<ExtractionSnapshot?> FindSnapshotAsync(StoredDocument document, string snapshotId,
        CancellationToken cancellationToken)
    {
        string directory = SnapshotPath(document.StorageId, snapshotId);
        if (!Directory.Exists(directory))
        {
            return null;
        }
        var snapshot = await ReadMessageAsync(Path.Combine(directory, "snapshot.pb"), ExtractionSnapshot.Parser,
            DocumentTransferLimits.MaxSnapshotMessageBytes, cancellationToken);
        if (snapshot.SnapshotId != snapshotId || snapshot.StorageId != document.StorageId ||
            snapshot.SourceSha256 != document.Sha256 ||
            (snapshot.HasFailure
                ? snapshot.CanonicalText.Length != 0 || snapshot.HasContextSha256
                : !snapshot.HasContextSha256 || string.IsNullOrWhiteSpace(snapshot.CanonicalText) ||
                  snapshot.ContextSha256 != HashText(snapshot.CanonicalText)) ||
            !File.Exists(Path.Combine(directory, "core.json")))
        {
            throw Error(StatusCode.DataLoss, "Stored extraction snapshot is invalid.");
        }
        return snapshot;
    }

    public async Task SaveSnapshotAsync(ExtractionSnapshot snapshot, DocumentProcessingResult result,
        CancellationToken cancellationToken)
    {
        if (snapshot.CalculateSize() > DocumentTransferLimits.MaxSnapshotMessageBytes)
        {
            throw Error(StatusCode.ResourceExhausted, "Extraction response exceeds the message limit.");
        }
        string target = SnapshotPath(snapshot.StorageId, snapshot.SnapshotId);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string staging = NewStagingDirectory();
        try
        {
            await WriteBytesAsync(Path.Combine(staging, "snapshot.pb"), snapshot.ToByteArray(), cancellationToken);
            await using (var output = OpenNew(Path.Combine(staging, "core.json")))
            {
                // Core's JSON representation retains source/diagram/OCR metadata, not raw image bytes.
                // The original document is retained separately for re-extraction.
                await JsonSerializer.SerializeAsync(output, result, cancellationToken: cancellationToken);
                if (output.Length > MaxPrivateSnapshotBytes)
                {
                    throw Error(StatusCode.ResourceExhausted, "Private extraction snapshot exceeds the storage limit.");
                }
                output.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
        }
        finally
        {
            Cleanup(staging);
        }
    }

    private string DocumentPath(string storageId)
    {
        if (!IsHash(storageId))
        {
            throw Error(StatusCode.InvalidArgument, "Invalid storage ID.");
        }
        return Path.Combine(_documents, storageId);
    }

    private string SnapshotPath(string storageId, string snapshotId)
    {
        if (!IsHash(snapshotId))
        {
            throw Error(StatusCode.InvalidArgument, "Invalid snapshot ID.");
        }
        return Path.Combine(DocumentPath(storageId), "snapshots", snapshotId);
    }

    private static bool IsHash(string value) => value.Length == 64 &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsSafeFileName(string value) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 255 && value is not ("." or "..") &&
        !value.Any(c => char.IsControl(c) || c is '/' or '\\' or ':');

    internal static string HashText(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private string NewStagingDirectory() =>
        Directory.CreateDirectory(Path.Combine(_staging, Guid.NewGuid().ToString("N"))).FullName;

    private static FileStream OpenNew(string path) => new(path, FileMode.CreateNew, FileAccess.Write,
        FileShare.None, DocumentTransferLimits.MaxChunkBytes, FileOptions.Asynchronous);

    private static async Task WriteBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        await using var output = OpenNew(path);
        await output.WriteAsync(bytes.AsMemory(), cancellationToken);
        output.Flush(flushToDisk: true);
    }

    private static async Task<T> ReadMessageAsync<T>(string path, MessageParser<T> parser, int maxBytes,
        CancellationToken cancellationToken) where T : IMessage<T>
    {
        if (!File.Exists(path) || new FileInfo(path).Length is <= 0 || new FileInfo(path).Length > maxBytes)
        {
            throw Error(StatusCode.DataLoss, "Stored metadata is missing or exceeds its limit.");
        }
        try
        {
            return parser.ParseFrom(await File.ReadAllBytesAsync(path, cancellationToken));
        }
        catch (InvalidProtocolBufferException)
        {
            throw Error(StatusCode.DataLoss, "Stored metadata is malformed.");
        }
    }

    private void Cleanup(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Document staging cleanup failed ({ExceptionType}).", ex.GetType().Name);
        }
    }

    private static RpcException Error(StatusCode code, string detail) => new(new Status(code, detail));

    public void Dispose()
    {
        _writerLock.Dispose();
        _gate.Dispose();
    }

    private sealed class OperationLease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
