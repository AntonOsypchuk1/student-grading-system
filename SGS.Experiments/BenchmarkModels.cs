using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using SGS.Application.Models.DocumentProcessing;
using SGS.Application.Services.Document.Processing;

namespace SGS.Experiments;

public enum ReferenceKind
{
    Unlabeled,
    Synthetic,
    Teacher,
    Provisional
}

public enum WorkType
{
    Theoretical,
    Laboratory,
    Programming
}

public sealed record BenchmarkDataset(
    string Id,
    string Version,
    IReadOnlyList<BenchmarkCase> Cases);

public sealed record BenchmarkCase(
    string Id,
    WorkType WorkType,
    string Question,
    double MaxScore,
    IReadOnlyList<BenchmarkCriterion> Criteria,
    ReferenceGrade Reference,
    string? SubmissionFile = null,
    string? SubmissionText = null);

public sealed record BenchmarkCriterion(
    string Id,
    string Description,
    double MaxScore,
    double Weight,
    IReadOnlyList<BenchmarkConcept> Concepts);

public sealed record BenchmarkConcept(
    string Id,
    IReadOnlyList<string> Alternatives,
    bool Required = false);

public sealed record ReferenceGrade(
    ReferenceKind Kind,
    double? Score,
    string Note,
    IReadOnlyList<CriterionReference>? Criteria = null);

public sealed record CriterionReference(string CriterionId, double Score, string Note, IReadOnlyList<int> Pages);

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
    string? DiagramRecognitionProfile = null);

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

public static class BenchmarkJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter(
                JsonNamingPolicy.CamelCase,
                allowIntegerValues: false)
        }
    };

    public static readonly JsonSerializerOptions Lines = new(Options)
    {
        WriteIndented = false
    };
}
