namespace SGS.Domain.Entities;

/// <summary>Immutable teacher decision and publication record. The AI artifacts remain on the job.</summary>
public sealed class AtomicGradeReview
{
    private AtomicGradeReview()
    {
    }

    public AtomicGradeReview(Guid jobId, Guid gradeId, Guid reviewedByUserId, double? candidateScore,
        double approvedScore, double maxScore, int publishedGrade, string decisionsJson, string? note)
    {
        Id = Guid.NewGuid();
        JobId = jobId;
        GradeId = gradeId;
        ReviewedByUserId = reviewedByUserId;
        CandidateScore = candidateScore;
        ApprovedScore = approvedScore;
        MaxScore = maxScore;
        PublishedGrade = publishedGrade;
        DecisionsJson = decisionsJson;
        Note = note;
        PublishedAtUtc = DateTime.UtcNow;
    }

    public Guid Id { get; private set; }
    public Guid JobId { get; private set; }
    public Guid GradeId { get; private set; }
    public Guid ReviewedByUserId { get; private set; }
    public DateTime PublishedAtUtc { get; private set; }
    public double? CandidateScore { get; private set; }
    public double ApprovedScore { get; private set; }
    public double MaxScore { get; private set; }
    public int PublishedGrade { get; private set; }
    public string DecisionsJson { get; private set; } = null!;
    public string? Note { get; private set; }
}
