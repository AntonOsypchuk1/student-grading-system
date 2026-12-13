using SGS.DocumentProcessing.Models;
using SGS.Evidence;

namespace SGS.DocumentProcessing.Services.Processing;

public static class StructuredEvidenceSerializer
{
    public static string SerializeBlock(DocumentBlock block, DocumentSource source,
        string? continuationRoot = null, VisualEvidenceInfo? visual = null)
    {
        string text = WithVisualStatus(block.Text, source.VisualEvidence ?? visual);
        return block.Kind switch
        {
            // Native PDF table blocks already contain compact pipe rows and a generated marker.
            DocumentContentKind.Table when source.TableRegion is not null => continuationRoot is null
                ? block.Text : StructuredEvidenceFormat.MarkContinuation(block.Text, continuationRoot),
            DocumentContentKind.OcrText => StructuredEvidenceFormat.WrapVisual(text, false, source.ImageId),
            DocumentContentKind.Diagram => StructuredEvidenceFormat.WrapVisual(text, true, source.ImageId),
            DocumentContentKind.VisualEvidence => StructuredEvidenceFormat.WrapRecognition(text, source.ImageId),
            _ => StructuredEvidenceFormat.EscapeReservedLines(block.Text)
        };
    }

    public static string SerializeUnavailable(DocumentSource source) => StructuredEvidenceFormat.WrapRecognition(
        StructuredEvidenceFormat.VisualUnavailable + "\nNo usable visual interpretation is available; this is not evidence of an error.",
        source.ImageId);

    private static string WithVisualStatus(string text, VisualEvidenceInfo? visual)
    {
        if (visual is null)
        {
            return text;
        }

        return GetVisualStatus(visual) + "\n" + text;
    }

    private static string GetVisualStatus(VisualEvidenceInfo visual)
    {
        var evidence = visual.Evidence;
        if (visual.Status != "completed" || evidence is null || evidence.Readability == "unreadable" ||
            (evidence.Observations.Count == 0 && evidence.Relationships.Count == 0))
        {
            return StructuredEvidenceFormat.VisualUnavailable;
        }

        if (evidence.Readability != "readable" || evidence.UnresolvedRelationships is not { Count: 0 })
        {
            return StructuredEvidenceFormat.VisualUncertain;
        }

        // Free-text caveats may be material or merely describe the scope of the image.
        // Keep elevated review risk without automatically withholding all image-based credit.
        return evidence.Limitations.Count > 0
            ? StructuredEvidenceFormat.VisualLimited : StructuredEvidenceFormat.VisualProvisional;
    }
}
