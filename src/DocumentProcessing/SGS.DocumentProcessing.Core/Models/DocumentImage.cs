using System.Text.Json.Serialization;

namespace SGS.DocumentProcessing.Models;

public sealed record DocumentImage(
    string ImageId,
    string SourceId,
    int? PageNumber,
    string? SectionPath,
    string ContentType,
    int? PixelWidth,
    int? PixelHeight,
    ImageBounds? Bounds,
    [property: JsonIgnore] byte[] Bytes)
{
    // Retain decorative images for inspection but avoid OCR of likely PDF furniture.
    public bool IsLikelyDecorative { get; init; }

    // Set only when opt-in normalization changes the original extracted bytes.
    [JsonIgnore]
    public string? OriginalSha256 { get; init; }
}
