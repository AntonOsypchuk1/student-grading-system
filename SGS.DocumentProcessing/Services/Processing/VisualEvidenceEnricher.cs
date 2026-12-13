using System.Security.Cryptography;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Appends independent machine interpretations after OCR, preserving every image occurrence.</summary>
public sealed class VisualEvidenceEnricher(IVisualEvidenceProvider provider)
{
    public async Task<ExtractedDocument> EnrichAsync(ExtractedDocument document, CancellationToken cancellationToken = default)
    {
        if (document.Sources.Any(source => source.VisualEvidence is not null))
        {
            throw new InvalidOperationException("Visual evidence has already been attached.");
        }

        var sources = document.Sources.ToList();
        var blocks = document.Blocks.ToList();
        var warnings = document.Warnings.ToList();
        var cache = new Dictionary<string, VisualRecognitionResult>(StringComparer.Ordinal);
        foreach (var image in document.Images.Where(image => !image.IsLikelyDecorative))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string hash = Convert.ToHexString(SHA256.HashData(image.Bytes)).ToLowerInvariant();
            string key = $"{image.ContentType}:{hash}";
            if (!cache.TryGetValue(key, out var result))
            {
                result = await RecognizeAsync(image, cancellationToken);
                cache.Add(key, result);
            }

            AppendEvidence(image, hash, result, sources, blocks, warnings);
        }

        return document with
        {
            Sources = sources,
            Blocks = blocks,
            Warnings = warnings,
            Status = blocks.Count == 0 ? ExtractionStatus.Unreadable :
                document.Images.Count > 0 ? ExtractionStatus.Partial : document.Status
        };
    }

    private async Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken)
    {
        try
        {
            var result = await provider.RecognizeAsync(image, cancellationToken);
            if (result.Status == "completed" && !VisualRecognitionClient.IsValid(result.Evidence, precisionOriented: true))
            {
                return result with { Status = "failed", Evidence = null, Failure = "Invalid precision evidence." };
            }
            return result;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new("failed", null, null, null, null, null, $"Visual recognition failed ({ex.GetType().Name}).");
        }
    }

    private static void AppendEvidence(DocumentImage image, string hash, VisualRecognitionResult result,
        List<DocumentSource> sources, List<DocumentBlock> blocks, List<string> warnings)
    {
        string sourceId = $"visual-{image.ImageId}";
        var evidence = result.Status == "completed" ? result.Evidence : null;
        string text = evidence is not null && evidence.Readability != "unreadable" &&
            (evidence.Observations.Count > 0 || evidence.Relationships.Count > 0)
            ? FormatEvidence(evidence) : "";

        sources.Add(new DocumentSource(sourceId, image.PageNumber, text,
            text.Length == 0 ? SourceExtractionStatus.EmptyOrUnreadable : SourceExtractionStatus.Extracted)
        {
            ImageId = image.ImageId,
            VisualEvidence = new VisualEvidenceInfo(hash, image.OriginalSha256, image.SourceId, image.Bounds,
                VisualRecognitionClient.PrecisionProfile, result.Status, result.Model, result.Provider,
                result.GenerationId, evidence, result.Failure)
        });

        if (text.Length > 0)
        {
            blocks.Add(new DocumentBlock(sourceId, DocumentContentKind.VisualEvidence, text, image.SectionPath, sourceId, 0));
        }
        if (result.Status == "failed")
        {
            warnings.Add($"Visual recognition failed for {image.ImageId}.");
        }
    }

    private static string FormatEvidence(VisualRecognition evidence)
    {
        var lines = new List<string>
        {
            "Unverified machine visual reconstruction; OCR and vision describe the same image, not independent proof.",
            $"Kind: {evidence.Kind}; readability: {evidence.Readability}. Readability is not reconstruction confidence."
        };
        lines.AddRange(evidence.Observations.Select(item => $"Observation: {OneLine(item)}"));
        lines.AddRange(evidence.Relationships.Select(item =>
            $"Reported relationship: {OneLine(item.From)} -> {OneLine(item.To)} ({OneLine(item.Relation)})"));
        lines.AddRange(evidence.UnresolvedRelationships!.Select(item =>
            $"Unresolved (not evidence of an error): {OneLine(item.Description)}; {OneLine(item.Reason)}"));
        lines.AddRange(evidence.Limitations.Select(item => $"Limitation: {OneLine(item)}"));
        return string.Join('\n', lines);
    }

    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Trim();
}
