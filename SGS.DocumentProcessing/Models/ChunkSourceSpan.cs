namespace SGS.DocumentProcessing.Models;

public sealed record ChunkSourceSpan(
    string BlockId,
    string SourceId,
    int? PageNumber,
    int StartOffset,
    int Length);
