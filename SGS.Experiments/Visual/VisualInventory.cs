using SGS.DocumentProcessing.Models;

namespace SGS.Experiments.Visual;

internal sealed record VisualOccurrence(
    string CaseId,
    string ImageId,
    string SourceId,
    int? PageNumber,
    ImageBounds? Bounds,
    int OcrCharacters,
    bool HasLocalDiagram,
    bool SuggestedPilot);

internal sealed record VisualAsset(
    string Sha256,
    string ContentType,
    string RelativePath,
    int Bytes,
    int? PixelWidth,
    int? PixelHeight,
    List<VisualOccurrence> Occurrences)
{
    // Legacy wire name: new inventories mark every supported asset eligible.
    public bool SuggestedPilot => Occurrences.Any(occurrence => occurrence.SuggestedPilot);
    public bool SupportedImageFormat => ContentType is "image/png" or "image/jpeg";
}

internal sealed record VisualCaseSummary(
    string CaseId,
    int Detected,
    int Decorative,
    int NonDecorative,
    int Recognized,
    int LocalDiagrams);

internal sealed record VisualInventory(
    string Profile,
    string ManifestSha256,
    string PreparedSha256,
    IReadOnlyList<VisualCaseSummary> Cases,
    IReadOnlyList<VisualAsset> Assets);
