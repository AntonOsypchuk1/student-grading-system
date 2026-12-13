using Grpc.Core;
using SGS.Application.Interfaces;
using SGS.DocumentProcessing.Client;

namespace SGS.Application.Services.Document.Storage;

/// <summary>Routes storage by persisted identity; the migration switch affects new uploads only.</summary>
public sealed class RoutedFileStorageService(IFileStorageService legacy, IDocumentProcessingClient? remote,
    bool useRemoteForNewUploads) : IFileStorageService
{
    public async Task<string> SaveFileAsync(string fileName, byte[] fileContent,
        CancellationToken cancellationToken = default)
    {
        if (!useRemoteForNewUploads)
        {
            return await legacy.SaveFileAsync(fileName, fileContent, cancellationToken);
        }

        using var source = new MemoryStream(fileContent, writable: false);
        // One ID for this logical upload. Do not retry an ambiguous network failure
        // with a new ID or fall back to the old store.
        var stored = await RequireRemote().UploadAsync(Guid.NewGuid(), fileName, source,
            new CallOptions(cancellationToken: cancellationToken));
        return RemoteStorageReference.Create(stored.StorageId);
    }

    public async Task<byte[]> GetFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!RemoteStorageReference.TryGetId(filePath, out string? storageId))
        {
            return await legacy.GetFileAsync(filePath, cancellationToken);
        }

        using var destination = new MemoryStream();
        // The typed client verifies size and SHA-256; failed/partial downloads are discarded.
        await RequireRemote().DownloadAsync(storageId, destination,
            new CallOptions(cancellationToken: cancellationToken));
        return destination.ToArray();
    }

    public async Task DeleteFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!RemoteStorageReference.TryGetId(filePath, out string? storageId))
        {
            await legacy.DeleteFileAsync(filePath, cancellationToken);
            return;
        }

        // Idempotent delete: the old file storage contract also tolerates an absent file.
        await RequireRemote().DeleteAsync(storageId, new CallOptions(cancellationToken: cancellationToken));
    }

    internal async Task<string> ReadRemoteLegacyTextAsync(string storageId, CancellationToken cancellationToken)
    {
        var response = await RequireRemote().ExtractLegacyTextAsync(storageId,
            new CallOptions(cancellationToken: cancellationToken));
        return response.Text;
    }

    private IDocumentProcessingClient RequireRemote() => remote ??
        throw new InvalidOperationException("Remote document storage is not configured.");
}
