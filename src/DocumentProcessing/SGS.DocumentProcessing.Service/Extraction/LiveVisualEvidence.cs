using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Service.Storage;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessing.Service.Extraction;

// External visual recognition is explicitly enabled by the operator.
// Every extraction owns its own request budget and recognition cache.
internal sealed class LiveVisualEvidence
{
    private const int RequestTimeoutSeconds = 20;
    private readonly string _model;
    private readonly string _provider;
    private readonly string _apiKey;
    private readonly string _language;
    private readonly int _maxRequests;
    private readonly DocumentImageExtractor _images = new(normalizeSoftMasks: true);

    internal LiveVisualEvidence(IConfiguration configuration)
    {
        var settings = configuration.GetSection("DocumentVisualEvidence");
        _model = settings["Model"] ?? "openai/gpt-4.1-mini";
        _provider = settings["Provider"] ?? "openai";
        _apiKey = settings["ApiKey"] ?? "";
        _language = settings["Language"] ?? "en";
        _maxRequests = settings.GetValue("MaxRequestsPerDocument", 8);

        if (string.IsNullOrWhiteSpace(_model) || !_model.Contains('/') ||
            string.IsNullOrWhiteSpace(_provider) || string.IsNullOrWhiteSpace(_apiKey) ||
            _maxRequests is < 1 or > 12)
        {
            throw new InvalidOperationException("Configure a visual model, provider, API key and a per-document budget of 1–12 requests.");
        }

        // Changing recognition settings must invalidate old extraction snapshots.
        // Never include the API key in the extraction profile.
        Fingerprint = DiskDocumentStore.HashText(JsonSerializer.Serialize(new
        {
            Profile = VisualRecognitionClient.PrecisionProfile,
            PromptHash = DiskDocumentStore.HashText(VisualRecognitionClient.PromptForLanguage(_language)),
            VisualRecognitionClient.MaxOutputTokens,
            Model = _model,
            Provider = _provider,
            MaxRequests = _maxRequests,
            RequestTimeoutSeconds
        }));
    }

    internal string Fingerprint { get; }

    internal async Task<DocumentProcessingResult> EnrichAsync(byte[] pdf, DocumentProcessingResult result,
        IDocumentChunker chunker, ChunkingOptions chunking, CancellationToken token)
    {
        // Use the same normalized images as the experiment, without changing OCR input.
        var normalized = _images.ExtractImages(pdf, result.Document, token);
        var images = normalized.Images.Where(image => !image.IsLikelyDecorative).ToArray();
        if (images.Length == 0)
        {
            return result;
        }

        // Enabling live recognition authorizes eligible images in this document only.
        // The existing provider rejects unsupported images, limits requests and deduplicates.
        var approvedHashes = images.Select(image => Convert.ToHexString(SHA256.HashData(image.Bytes)));
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds)
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        using var provider = new ApprovedVisualEvidenceProvider(client, _model, _provider,
            approvedHashes, _maxRequests, _language);

        var document = await new VisualEvidenceEnricher(provider).EnrichAsync(
            result.Document with { Images = images }, token);

        // Preserve original OCR image metadata and rebuild chunks with the new evidence.
        document = document with { Images = result.Document.Images };
        return new DocumentProcessingResult(document, chunker.Chunk(document, chunking));
    }
}
