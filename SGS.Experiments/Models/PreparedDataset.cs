using System.Text.Json.Serialization;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.Experiments.Models;

// Both the full, non-overlapping text and the original chunks are frozen for later retrieval experiments.
public sealed record PreparedDataset(
    BenchmarkDataset Dataset,
    string ManifestSha256,
    string ExtractionMode,
    string OcrLanguages,
    IReadOnlyList<PreparedCase> Submissions,
    ChunkingOptions? Chunking = null,
    int? OcrPageSegmentationMode = null,
    int? OcrImageScaleFactor = null,
    bool? OcrConvertToGrayscale = null,
    bool? OcrFallbackToSparseText = null,
    string? DiagramRecognitionProfile = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualPreparationProvenance? VisualPreparation { get; init; }
}

public sealed record VisualPreparationProvenance(string Profile, string BasePreparedSha256,
    string InventorySha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RunSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ResultsSha256,
    string Model, string Provider)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<VisualPreparationRun>? Runs { get; init; }
}

public sealed record VisualPreparationRun(string InventorySha256, string RunSha256, string ResultsSha256, int AssetCount);

public sealed record PreparedCase(
    string CaseId,
    string SourceSha256,
    string Text,
    ExtractionStatus Status,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<DocumentSource> Sources,
    IReadOnlyList<DocumentChunk> Chunks,
    OcrPreparationSummary? OcrSummary = null,
    IReadOnlyList<DocumentBlock>? Blocks = null);

public sealed record OcrPreparationSummary(int Detected, int Recognized, int NoText, int Skipped,
    int Failed, int FallbackAttempts, int FallbackRecovered, IReadOnlyList<string> NoTextImageIds);
