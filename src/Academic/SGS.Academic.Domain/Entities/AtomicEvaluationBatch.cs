namespace SGS.Domain.Entities;

/// <summary>Immutable admission receipt. Individual jobs remain the source of execution state.</summary>
public sealed class AtomicEvaluationBatch
{
    private AtomicEvaluationBatch()
    {
    }

    public AtomicEvaluationBatch(Guid id, Guid assignmentId, Guid rubricVersionId, Guid requestedByUserId,
        string entriesJson)
    {
        Id = id;
        AssignmentId = assignmentId;
        RubricVersionId = rubricVersionId;
        RequestedByUserId = requestedByUserId;
        EntriesJson = entriesJson;
        CreatedAtUtc = DateTime.UtcNow;
    }

    public Guid Id { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid RubricVersionId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public string EntriesJson { get; private set; } = null!;
}
