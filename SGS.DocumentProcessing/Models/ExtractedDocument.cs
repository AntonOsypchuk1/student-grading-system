namespace SGS.DocumentProcessing.Models;

public sealed record ExtractedDocument(
    string DocumentId,
    DocumentFormat Format,
    IReadOnlyList<DocumentSource> Sources,
    IReadOnlyList<DocumentBlock> Blocks,
    ExtractionStatus Status,
    IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<DocumentImage> Images { get; init; } = [];
    public IReadOnlyList<ImageOcrResult> OcrResults { get; init; } = [];

    public DocumentSource Resolve(string sourceId) =>
        Sources.Single(s => s.SourceId == sourceId);
}
