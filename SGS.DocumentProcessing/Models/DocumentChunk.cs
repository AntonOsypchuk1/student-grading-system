namespace SGS.DocumentProcessing.Models;

public sealed record DocumentChunk(
    string ChunkId,
    string DocumentId,
    string Text,
    string? SectionPath,
    int EstimatedTokens,
    IReadOnlyList<ChunkSourceSpan> Sources);
