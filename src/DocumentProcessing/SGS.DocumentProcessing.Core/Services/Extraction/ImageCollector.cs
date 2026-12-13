using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Extraction;

internal sealed class ImageCollector(IReadOnlyList<string> warnings)
{
    private const int MaxImages = 256;
    internal const int MaxImageBytes = 16 * 1024 * 1024;
    private const long MaxTotalBytes = 64L * 1024 * 1024;

    private long _totalBytes;
    public List<DocumentImage> Images { get; } = [];
    public List<string> Warnings { get; } = [.. warnings];
    public HashSet<string> ObservedSourceIds { get; } = new(StringComparer.Ordinal);
    public bool Incomplete { get; private set; }

    public void Warn(string warning)
    {
        Incomplete = true;
        if (!Warnings.Contains(warning))
        {
            Warnings.Add(warning);
        }
    }

    public bool CanAdd()
    {
        if (Images.Count < MaxImages && _totalBytes < MaxTotalBytes)
        {
            return true;
        }

        Warn("Image extraction limit reached; remaining images were not extracted.");
        return false;
    }

    public void Add(string sourceId, int? page, string? section, string mimeType,
        int? width, int? height, ImageBounds? bounds, byte[] bytes, bool decorative, string? originalSha256 = null)
    {
        if (!CanAdd())
        {
            return;
        }

        if (bytes.Length == 0 || bytes.Length > MaxImageBytes || _totalBytes + bytes.Length > MaxTotalBytes)
        {
            Warn("An embedded image was empty or exceeded the image byte limit.");
            return;
        }
        Images.Add(new DocumentImage($"img-{Images.Count + 1:D6}", sourceId, page,
            section, mimeType, width, height, bounds, bytes)
        {
            IsLikelyDecorative = decorative,
            OriginalSha256 = originalSha256
        });
        _totalBytes += bytes.Length;
    }
}
