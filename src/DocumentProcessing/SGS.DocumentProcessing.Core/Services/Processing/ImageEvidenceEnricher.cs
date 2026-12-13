using System.Security.Cryptography;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Appends OCR and diagram evidence without rewriting native document sources.</summary>
internal sealed class ImageEvidenceEnricher(
    IImageOcrProvider ocrProvider,
    IDiagramRecognizer? diagramRecognizer)
{
    public async Task<ExtractedDocument> EnrichAsync(ExtractedDocument document,
        CancellationToken cancellationToken)
    {
        var sources = document.Sources.ToList();
        var blocks = document.Blocks.ToList();
        var warnings = document.Warnings.ToList();
        var results = new List<ImageOcrResult>();
        // Caches are per submission. Each occurrence still has its own source and page references.
        var ocrCache = new Dictionary<string, OcrRecognition>(StringComparer.Ordinal);
        var diagramCache = new Dictionary<string, DiagramGraph?>(StringComparer.Ordinal);

        foreach (var image in document.Images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? key = GetCacheKey(image);
            var recognition = await RecognizeAsync(image, key, ocrCache, cancellationToken);
            var result = ToOcrResult(image, recognition);
            results.Add(result);

            if (result.Status == OcrStatus.Recognized)
            {
                AppendEvidence(image, $"ocr-{image.ImageId}", result.Text,
                    DocumentContentKind.OcrText, sources, blocks);
            }
            else if (result.Status == OcrStatus.Failed)
            {
                warnings.Add($"OCR failed for {image.ImageId}: {recognition.Reason}");
            }

            // A diagram may contain recognizable labels even if whole-image OCR failed.
            await AddDiagramEvidenceAsync(image, key, diagramCache, sources, blocks, warnings, cancellationToken);
        }

        // OCR provides text, not full image understanding.
        var status = blocks.Count == 0 ? ExtractionStatus.Unreadable :
            document.Images.Count > 0 ? ExtractionStatus.Partial : document.Status;

        return document with
        {
            Sources = sources,
            Blocks = blocks,
            OcrResults = results,
            Warnings = warnings,
            Status = status
        };
    }

    private static string? GetCacheKey(DocumentImage image)
    {
        if (image.IsLikelyDecorative)
        {
            return null;
        }

        string hash = Convert.ToHexString(SHA256.HashData(image.Bytes));
        return $"{image.ContentType}:{hash}";
    }

    private async Task<OcrRecognition> RecognizeAsync(DocumentImage image, string? key,
        Dictionary<string, OcrRecognition> cache, CancellationToken cancellationToken)
    {
        if (key is null)
        {
            return new(OcrStatus.Skipped, Reason: "Likely decorative masked PDF image.");
        }

        if (!cache.TryGetValue(key, out var recognition))
        {
            recognition = await ocrProvider.RecognizeAsync(image, cancellationToken);
            cache.Add(key, recognition);
        }

        return recognition;
    }

    private static ImageOcrResult ToOcrResult(DocumentImage image, OcrRecognition recognition)
    {
        string text = recognition.Status == OcrStatus.Recognized
            ? ExtractionTextUtilities.Normalize(recognition.Text).Trim()
            : "";
        var status = recognition.Status == OcrStatus.Recognized && text.Length == 0
            ? OcrStatus.NoText
            : recognition.Status;

        return new ImageOcrResult(image.ImageId, status, text, recognition.Reason)
        {
            MeanConfidence = status == OcrStatus.Recognized ? recognition.MeanConfidence : null,
            FallbackUsed = recognition.FallbackUsed
        };
    }

    private async Task AddDiagramEvidenceAsync(DocumentImage image, string? key,
        Dictionary<string, DiagramGraph?> cache, List<DocumentSource> sources,
        List<DocumentBlock> blocks, List<string> warnings, CancellationToken cancellationToken)
    {
        if (diagramRecognizer is null || key is null)
        {
            return;
        }

        try
        {
            if (!cache.TryGetValue(key, out var graph))
            {
                graph = await diagramRecognizer.RecognizeAsync(image, cancellationToken);
                cache.Add(key, graph);
            }

            if (graph is null)
            {
                return;
            }

            AppendEvidence(image, $"diagram-{image.ImageId}", graph.ToEvidenceText(),
                DocumentContentKind.Diagram, sources, blocks, graph);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            warnings.Add($"Diagram recognition failed for {image.ImageId} ({ex.GetType().Name}).");
        }
    }

    private static void AppendEvidence(DocumentImage image, string sourceId, string text,
        DocumentContentKind kind, List<DocumentSource> sources, List<DocumentBlock> blocks,
        DiagramGraph? graph = null)
    {
        sources.Add(new DocumentSource(sourceId, image.PageNumber, text, SourceExtractionStatus.Extracted)
        {
            ImageId = image.ImageId,
            Diagram = graph
        });
        blocks.Add(new DocumentBlock(sourceId, kind, text, image.SectionPath, sourceId, 0));
    }
}
