using System.Security.Cryptography;
using System.Text.Json;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Service.Storage;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessing.Service.Extraction;

// Trusted local recognition results. Match the normalized image bytes before using an interpretation.
internal sealed class CachedVisualEvidence : IVisualEvidenceProvider
{
    private readonly Dictionary<string, VisualRecognitionResult> _results = new(StringComparer.OrdinalIgnoreCase);
    private readonly DocumentImageExtractor _images = new(normalizeSoftMasks: true);

    internal CachedVisualEvidence(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Fingerprint = DiskDocumentStore.HashText(
            VisualRecognitionClient.PrecisionProfile + ":" + Hash(bytes));
        var entries = JsonSerializer.Deserialize<Entry[]>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (entries is not { Length: > 0 })
        {
            throw new InvalidDataException("The visual evidence cache must contain completed interpretations.");
        }

        foreach (var entry in entries)
        {
            if (entry?.Sha256 is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit) ||
                entry.Result is not { Status: "completed" } result ||
                !VisualRecognitionClient.IsValid(result.Evidence) || !_results.TryAdd(hash, result))
            {
                throw new InvalidDataException("Invalid or duplicate entry in the visual evidence cache.");
            }
        }
    }

    internal string Fingerprint { get; }

    internal async Task<DocumentProcessingResult> EnrichAsync(byte[] pdf, DocumentProcessingResult result,
        IDocumentChunker chunker, ChunkingOptions chunking, CancellationToken token)
    {
        // Normalize the images separately, so OCR uses the original extraction path.
        var normalized = _images.ExtractImages(pdf, result.Document, token);
        var matched = normalized.Images.Where(image => !image.IsLikelyDecorative &&
            _results.ContainsKey(Hash(image.Bytes))).ToArray();
        if (matched.Length == 0)
        {
            return result;
        }

        var document = await new VisualEvidenceEnricher(this).EnrichAsync(
            result.Document with { Images = matched }, token);
        document = document with { Images = result.Document.Images };
        return new DocumentProcessingResult(document, chunker.Chunk(document, chunking));
    }

    public Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_results[Hash(image.Bytes)]);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed record Entry(string Sha256, VisualRecognitionResult Result);
}
