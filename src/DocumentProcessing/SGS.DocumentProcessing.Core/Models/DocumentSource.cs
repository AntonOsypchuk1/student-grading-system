using System.Text.Json.Serialization;

namespace SGS.DocumentProcessing.Models;

// Source text is the canonical, normalized text against which offsets are verified.
// PDF: one native source per physical page, plus derived table/OCR/diagram sources.
// DOCX: one source for the document body; no
// reliable physical page number is asserted for non-paginated DOCX files.
public sealed record DocumentSource(
    string SourceId,
    int? PageNumber,
    string Text,
    SourceExtractionStatus Status,
    bool HasNonTextContent = false)
{
    // OCR has its own canonical text source; native text offsets never change.
    public string? ImageId { get; init; }
    public DiagramGraph? Diagram { get; init; }
    public PdfTableRegion? TableRegion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualEvidenceInfo? VisualEvidence { get; init; }
}
