using System.Text.Json.Serialization;

namespace SGS.Application.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StartAtomicEvaluationCommand(Guid RubricVersionId);

// Status polling intentionally does not expose raw model output or a final grade.
public sealed record AtomicEvaluationJobDto(Guid Id, Guid DocumentId, Guid AssignmentId,
    Guid RubricVersionId, string Status, string Model, string Provider, int MaxTokens, int ReviewBudget,
    DateTime CreatedAtUtc, DateTime? StartedAtUtc, DateTime? FinishedAtUtc,
    string? ExtractionSnapshotId, string? FailureCode);
