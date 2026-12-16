namespace SGS.Domain.Entities;

public enum AtomicEvaluationStatus
{
    Queued = 0,
    Running = 1,
    CancellationRequested = 2,
    ReviewRequired = 3,
    NoScore = 4,
    Failed = 5,
    Cancelled = 6,
    Interrupted = 7,
    Finalized = 8
}

/// <summary>One explicit grading attempt for a submitted document. Never an approved grade.</summary>
public sealed class AtomicEvaluationJob
{
    private AtomicEvaluationJob()
    {
    }

    public AtomicEvaluationJob(Guid documentId, Guid assignmentId, Guid rubricVersionId,
        Guid requestedByUserId, string storageId, string model, string provider, int maxTokens,
        int reviewBudget, Guid? previousJobId = null)
    {
        Id = Guid.NewGuid();
        DocumentId = documentId;
        AssignmentId = assignmentId;
        RubricVersionId = rubricVersionId;
        RequestedByUserId = requestedByUserId;
        StorageId = storageId;
        Model = model;
        Provider = provider;
        MaxTokens = maxTokens;
        ReviewBudget = reviewBudget;
        PreviousJobId = previousJobId;
        CreatedAtUtc = DateTime.UtcNow;
        Status = AtomicEvaluationStatus.Queued;
    }

    public Guid Id { get; private set; }
    public Guid DocumentId { get; private set; }
    public Guid? PreviousJobId { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid RubricVersionId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public string StorageId { get; private set; } = null!;
    public string Model { get; private set; } = null!;
    public string Provider { get; private set; } = null!;
    public int MaxTokens { get; private set; }
    public int ReviewBudget { get; private set; }
    public AtomicEvaluationStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? StartedAtUtc { get; private set; }
    public DateTime? FinishedAtUtc { get; private set; }
    public string? FailureCode { get; private set; }
    public string? ExtractionSnapshotId { get; private set; }
    // Exact protobuf wire projections, not mutable grades or a second document store.
    public byte[]? ExtractionPayload { get; private set; }
    public byte[]? ResponsePayload { get; private set; }

    public bool CanFinalizeManually() => Status is AtomicEvaluationStatus.NoScore or AtomicEvaluationStatus.Failed
        or AtomicEvaluationStatus.Cancelled or AtomicEvaluationStatus.Interrupted;

    public void MarkFinalized(bool manual = false)
    {
        if (manual ? !CanFinalizeManually() : Status != AtomicEvaluationStatus.ReviewRequired)
        {
            throw new InvalidOperationException("Only a reviewable evaluation may be finalized.");
        }

        Status = AtomicEvaluationStatus.Finalized;
    }

    public void Start()
    {
        if (Status != AtomicEvaluationStatus.Queued)
        {
            throw new InvalidOperationException("Only a queued evaluation may start.");
        }

        Status = AtomicEvaluationStatus.Running;
        StartedAtUtc = DateTime.UtcNow;
    }

    public void RecordExtraction(string snapshotId, byte[] payload)
    {
        if (Status != AtomicEvaluationStatus.Running || ExtractionPayload is not null)
        {
            throw new InvalidOperationException("An extraction may be recorded only once during execution.");
        }

        ExtractionSnapshotId = snapshotId;
        ExtractionPayload = payload;
    }

    public void RequestCancellation()
    {
        if (Status == AtomicEvaluationStatus.Queued)
        {
            Status = AtomicEvaluationStatus.Cancelled;
            FinishedAtUtc = DateTime.UtcNow;
        }
        else if (Status == AtomicEvaluationStatus.Running)
        {
            Status = AtomicEvaluationStatus.CancellationRequested;
        }
    }

    public void Finish(AtomicEvaluationStatus status, string? failureCode, byte[]? responsePayload = null)
    {
        if (Status is not (AtomicEvaluationStatus.Running or AtomicEvaluationStatus.CancellationRequested) ||
            status is not (AtomicEvaluationStatus.ReviewRequired or AtomicEvaluationStatus.NoScore or
                AtomicEvaluationStatus.Failed or AtomicEvaluationStatus.Interrupted))
        {
            throw new InvalidOperationException("Invalid evaluation completion transition.");
        }

        // Cancellation wins over a concurrent response. Retain any returned bytes for audit,
        // but do not expose a cancelled job as a candidate grade.
        bool cancelled = Status == AtomicEvaluationStatus.CancellationRequested;
        Status = cancelled ? AtomicEvaluationStatus.Cancelled : status;
        FailureCode = cancelled ? "cancelled_usage_may_have_occurred" : failureCode;
        ResponsePayload = responsePayload;
        FinishedAtUtc = DateTime.UtcNow;
    }
}
