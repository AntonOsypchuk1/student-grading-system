using SGS.DocumentProcessing.Models;
using SGS.Grading;

namespace SGS.Experiments.Comparisons;

internal static class StructuredEvidenceSerializer
{
    public static string SerializeBlock(DocumentBlock block, DocumentSource source,
        string? continuationRoot = null)
    {
        return block.Kind switch
        {
            // Native PDF table blocks already contain compact pipe rows and a generated marker.
            DocumentContentKind.Table when source.TableRegion is not null => continuationRoot is null
                ? block.Text : StructuredEvidenceFormat.MarkContinuation(block.Text, continuationRoot),
            DocumentContentKind.OcrText => StructuredEvidenceFormat.WrapVisual(block.Text, false, source.ImageId),
            DocumentContentKind.Diagram => StructuredEvidenceFormat.WrapVisual(block.Text, true, source.ImageId),
            DocumentContentKind.VisualEvidence => StructuredEvidenceFormat.WrapRecognition(block.Text, source.ImageId),
            _ => StructuredEvidenceFormat.EscapeReservedLines(block.Text)
        };
    }
}
