namespace SGS.Application.Interfaces;

public interface IFileStorageService
{
    Task<string> SaveFileAsync(string fileName, byte[] fileContent, CancellationToken cancellationToken = default);
    Task<byte[]> GetFileAsync(string filePath, CancellationToken cancellationToken = default);
    // Compatibility path for the existing flat-text grading workflow.
    Task<string> GetFileTextAsync(string filePath, CancellationToken cancellationToken = default);
    Task DeleteFileAsync(string filePath, CancellationToken cancellationToken = default);
}