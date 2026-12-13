using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Processes document bytes independently of upload/storage and of grading.</summary>
public sealed class DocumentProcessor(
    IEnumerable<IStructuredDocumentTextExtractor> extractors,
    IDocumentChunker chunker,
    IDocumentImageExtractor? imageExtractor = null,
    IImageOcrProvider? ocrProvider = null,
    IDiagramRecognizer? diagramRecognizer = null,
    IVisualEvidenceProvider? visualEvidenceProvider = null) : IDocumentProcessor, IDisposable
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private readonly IDocumentImageExtractor _imageExtractor = imageExtractor ?? new DocumentImageExtractor(normalizeSoftMasks: visualEvidenceProvider is not null);
    private readonly IImageOcrProvider _ocrProvider = ocrProvider ?? new TesseractImageOcrProvider(new TesseractOcrOptions());
    private readonly bool _ownsOcrProvider = ocrProvider is null;

    public void Dispose()
    {
        if (_ownsOcrProvider && _ocrProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    public Task<DocumentProcessingResult> ProcessAsync(
        string fileName, byte[] fileBytes, ChunkingOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ProcessCoreAsync(fileName, fileBytes, options, false, cancellationToken);

    public Task<DocumentProcessingResult> ProcessWithOcrAsync(
        string fileName, byte[] fileBytes, ChunkingOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ProcessCoreAsync(fileName, fileBytes, options, true, cancellationToken);

    private async Task<DocumentProcessingResult> ProcessCoreAsync(
        string fileName, byte[] fileBytes, ChunkingOptions? options, bool recognizeImages,
        CancellationToken cancellationToken)
    {
        ValidateInput(fileName, fileBytes);

        options ??= new ChunkingOptions();
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        var extractor = extractors.FirstOrDefault(x => x.CanExtract(fileName))
            ?? throw new NotSupportedException($"Structured extraction is unavailable for {Path.GetExtension(fileName)}.");
        var document = await extractor.ExtractStructuredAsync(fileBytes, cancellationToken);
        document = _imageExtractor.ExtractImages(fileBytes, document, cancellationToken);
        if (recognizeImages)
        {
            var enricher = new ImageEvidenceEnricher(_ocrProvider, diagramRecognizer);
            document = await enricher.EnrichAsync(document, cancellationToken);
            if (visualEvidenceProvider is not null)
            {
                document = await new VisualEvidenceEnricher(visualEvidenceProvider).EnrichAsync(document, cancellationToken);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new DocumentProcessingResult(document, chunker.Chunk(document, options));
    }

    private static void ValidateInput(string fileName, byte[] fileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(fileBytes);

        if (fileBytes.Length == 0)
        {
            throw new InvalidDataException("Empty document is not supported.");
        }

        if (fileBytes.Length > MaxBytes)
        {
            throw new InvalidDataException("Document exceeds the 32 MiB extraction limit.");
        }
    }
}
