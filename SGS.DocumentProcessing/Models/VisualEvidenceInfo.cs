namespace SGS.DocumentProcessing.Models;

/// <summary>Machine reconstruction, not a verified description of the student's work.</summary>
public sealed record VisualEvidenceInfo(string Sha256, string? OriginalSha256, string ParentSourceId,
    ImageBounds? Bounds, string Profile, string Status, string? Model, string? Provider,
    string? GenerationId, VisualRecognition? Evidence, string? Failure);
