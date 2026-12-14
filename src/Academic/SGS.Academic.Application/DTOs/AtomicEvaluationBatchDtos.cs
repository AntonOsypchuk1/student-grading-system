using System.Text.Json.Serialization;

namespace SGS.Application.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StartAtomicEvaluationBatchCommand(Guid BatchId, Guid AssignmentId, Guid RubricVersionId,
    IReadOnlyList<Guid>? DocumentIds);

public sealed record AtomicEvaluationBatchEntryDto(Guid DocumentId, string Admission, AtomicEvaluationJobDto? Job);

public sealed record AtomicEvaluationBatchDto(Guid Id, Guid AssignmentId, Guid RubricVersionId,
    DateTime CreatedAtUtc, int Accepted, int Existing, int Rejected, int Active, int ReviewRequired,
    int Finalized, int Unsuccessful, int MissingJobs, int MaximumNewModelRequests,
    IReadOnlyList<AtomicEvaluationBatchEntryDto> Entries);

public sealed record AtomicEvaluationBatchSummaryDto(Guid Id, Guid RubricVersionId, DateTime CreatedAtUtc);
