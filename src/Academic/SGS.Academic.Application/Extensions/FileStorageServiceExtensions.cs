using SGS.Application.Interfaces;
using SGS.DocumentProcessing.Interfaces;
using SGS.Application.Services.Document.Storage;

namespace SGS.Application.Extensions;

public static class FileStorageServiceExtensions
{
    /// <summary>
    /// Gets the text content of a file using the document text extraction manager
    /// </summary>
    public static async Task<string> GetFileTextAsync(
        this IFileStorageService fileStorage,
        string filePath,
        IDocumentTextExtractionManager extractionManager,
        CancellationToken cancellationToken = default)
    {
        if (RemoteStorageReference.TryGetId(filePath, out string? storageId))
        {
            if (fileStorage is not RoutedFileStorageService routedStorage)
            {
                throw new InvalidOperationException("Remote document storage is not configured.");
            }
            return await routedStorage.ReadRemoteLegacyTextAsync(storageId, cancellationToken);
        }

        byte[] fileBytes = await fileStorage.GetFileAsync(filePath, cancellationToken);

        return await extractionManager.ExtractTextAsync(filePath, fileBytes, cancellationToken);
    }
}