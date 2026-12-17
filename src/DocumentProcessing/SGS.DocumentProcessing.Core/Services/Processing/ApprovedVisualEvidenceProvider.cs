using System.Security.Cryptography;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Explicitly approved, bounded run-scoped recognition. No automatic retries or global cache.</summary>
public sealed class ApprovedVisualEvidenceProvider : IVisualEvidenceProvider, IDisposable
{
    private const int MaxImageBytes = 16 * 1024 * 1024;
    private readonly VisualRecognitionClient _client;
    private readonly string _provider;
    private readonly HashSet<string> _approvedHashes;
    private readonly int _maximumRequests;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<string, VisualRecognitionResult> _cache = new(StringComparer.Ordinal);
    private int _attemptedRequests;

    // The caller owns the authenticated HttpClient and must disable redirects and retries.
    public ApprovedVisualEvidenceProvider(HttpClient client, string model, string provider,
        IEnumerable<string> approvedHashes, int maximumRequests, string language = "en")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRequests);
        _client = new VisualRecognitionClient(client, model, provider, language);
        _provider = provider;
        _approvedHashes = approvedHashes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _maximumRequests = maximumRequests;
    }

    public async Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (image.IsLikelyDecorative || image.ContentType is not ("image/png" or "image/jpeg") ||
            image.Bytes.Length is <= 0 or > MaxImageBytes)
        {
            return Skipped("Unsupported or decorative image.");
        }

        byte[] bytes = image.Bytes.ToArray();
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!_approvedHashes.Contains(hash))
        {
            return Skipped("Image not approved for external recognition.");
        }

        string key = $"{image.ContentType}:{hash}";
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            if (_attemptedRequests >= _maximumRequests)
            {
                return Skipped("Visual request budget exhausted.");
            }

            _attemptedRequests++;
            var result = await _client.RecognizeAsync(image.ContentType, bytes, cancellationToken);
            if (result.Status == "completed" && !string.Equals(result.Provider, _provider, StringComparison.OrdinalIgnoreCase))
            {
                result = result with { Status = "failed", Evidence = null, Failure = "Unexpected response provider." };
            }
            _cache.Add(key, result);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private static VisualRecognitionResult Skipped(string reason) =>
        new("skipped", null, null, null, null, null, reason);
}
