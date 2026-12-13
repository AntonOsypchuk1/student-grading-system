namespace SGS.DocumentProcessing.Models;

public sealed record DocumentProcessingResult(
    ExtractedDocument Document,
    IReadOnlyList<DocumentChunk> Chunks);
