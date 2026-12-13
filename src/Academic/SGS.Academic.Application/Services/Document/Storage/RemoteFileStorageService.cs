using Grpc.Core;
using SGS.Application.Interfaces;
using SGS.DocumentProcessing.Client;

namespace SGS.Application.Services.Document.Storage;

/// <summary>Academic's adapter to the independently hosted document store.</summary>
public sealed class RemoteFileStorageService(IDocumentProcessingClient remote) : IFileStorageService
{
    public async Task<string> SaveFileAsync(string fileName, byte[] fileContent,
        CancellationToken cancellationToken = default)
    {
        using var source = new MemoryStream(fileContent, writable: false);
        // No fallback or automatic retry with a different upload identity.
        var stored = await remote.UploadAsync(Guid.NewGuid(), fileName, source,
            new CallOptions(cancellationToken: cancellationToken));
        return RemoteStorageReference.Create(stored.StorageId);
    }

    public async Task<byte[]> GetFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        string storageId = RemoteStorageReference.GetId(filePath);
        using var destination = new MemoryStream();
        await remote.DownloadAsync(storageId, destination, new CallOptions(cancellationToken: cancellationToken));
        return destination.ToArray();
    }

    public async Task<string> GetFileTextAsync(string filePath, CancellationToken cancellationToken = default)
    {
        string storageId = RemoteStorageReference.GetId(filePath);
        var response = await remote.ExtractLegacyTextAsync(storageId,
            new CallOptions(cancellationToken: cancellationToken));
        return response.Text;
    }

    public async Task DeleteFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        string storageId = RemoteStorageReference.GetId(filePath);
        // Preserve the existing idempotent delete contract.
        await remote.DeleteAsync(storageId, new CallOptions(cancellationToken: cancellationToken));
    }
}
