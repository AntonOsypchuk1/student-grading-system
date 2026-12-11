using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessing.Interfaces;

public interface IDocumentProcessor
{
    Task<DocumentProcessingResult> ProcessAsync(
        string fileName, byte[] fileBytes, ChunkingOptions? options = null,
        CancellationToken cancellationToken = default);

    // Opt-in: existing callers never depend on an installed OCR engine.
    Task<DocumentProcessingResult> ProcessWithOcrAsync(
        string fileName, byte[] fileBytes, ChunkingOptions? options = null,
        CancellationToken cancellationToken = default);
}
