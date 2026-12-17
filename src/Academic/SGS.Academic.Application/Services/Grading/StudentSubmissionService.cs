using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;
using SGS.Domain.Enums;

namespace SGS.Application.Services.Grading;

/// <summary>Read-only, student-owned assessment projection. Never executes extraction or grading.</summary>
public sealed class StudentSubmissionService(AppDbContext db)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<bool> IsStudentAsync(Guid userId, CancellationToken token) =>
        db.Users.AnyAsync(u => u.Id == userId && u.Role == UserRole.Student, token);

    public Task<bool> CanReadAssignmentAsync(Guid userId, Guid assignmentId, CancellationToken token) =>
        db.Assignments.AnyAsync(a => a.Id == assignmentId &&
            (a.AssignmentGroups.Any(g => db.Students.Any(s => s.UserId == userId && s.GroupId == g.GroupId)) ||
             a.Documents.Any(d => d.UserId == userId)), token);

    public async Task<IReadOnlyList<StudentSubmissionDto>> ListAsync(Guid userId, Guid? assignmentId, CancellationToken token)
    {
        var rows = await LoadAsync(userId, assignmentId, null, token);
        return rows.Select(Summarize).ToArray();
    }

    public async Task<StudentSubmissionResultDto?> GetAsync(Guid userId, Guid documentId, CancellationToken token)
    {
        var row = (await LoadAsync(userId, null, documentId, token)).SingleOrDefault();
        if (row is null) return null;
        var submission = Summarize(row);
        if (submission.Status != "published") return new(submission, null);
        if (row.Job is null)
        {
            int grade = submission.PublishedGrade!.Value;
            return new(submission, new("legacy", grade, 100, grade, null, null, null, []));
        }

        // Load only the immutable rubric and teacher decision record, never the model/extraction payload.
        var version = await db.AtomicRubricVersions.AsNoTracking().SingleOrDefaultAsync(v =>
            v.Id == row.Job.RubricVersionId && v.AssignmentId == row.Document.AssignmentId, token);
        var review = await db.AtomicGradeReviews.AsNoTracking().SingleOrDefaultAsync(r => r.JobId == row.Job.Id, token);
        try
        {
            if (version is null || review is null || row.Grade is null || review.GradeId != row.Grade.Id ||
                review.PublishedGrade != submission.PublishedGrade) throw Invalid();
            return new(submission, ProjectPublished(version, review));
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException or InvalidOperationException)
        {
            return new(submission with { Status = "unavailable", PublishedGrade = null }, null);
        }
    }

    // Keep this pure to test frozen weights and partial credit independently of EF and AI.
    public static StudentPublishedAssessmentDto ProjectPublished(AtomicRubricVersion version, AtomicGradeReview review)
    {
        var rubric = AtomicRubricDefinitionCodec.Read(version);
        var decisions = JsonSerializer.Deserialize<AtomicReviewedItemDto[]>(review.DecisionsJson, JsonOptions) ?? throw Invalid();
        if (decisions.Any(d => d is null) || decisions.Length != rubric.Criteria.Sum(c => c.Items.Count) ||
            decisions.Select(d => d.ItemId).Distinct(StringComparer.Ordinal).Count() != decisions.Length ||
            !Near(review.MaxScore, rubric.MaxScore) || !double.IsFinite(review.ApprovedScore) ||
            review.ApprovedScore < 0 || review.ApprovedScore > rubric.MaxScore ||
            review.PublishedGrade != (int)Math.Round(review.ApprovedScore / rubric.MaxScore * 100, MidpointRounding.AwayFromZero))
            throw Invalid();
        var byId = decisions.ToDictionary(d => d.ItemId, StringComparer.Ordinal);
        double totalWeight = rubric.Criteria.Sum(c => c.Weight);
        var criteria = rubric.Criteria.Select(c =>
        {
            double max = rubric.MaxScore * (c.Weight / totalWeight);
            var items = c.Items.Select(i =>
            {
                double possible = max * (i.Points / c.MaxScore);
                if (!byId.TryGetValue(i.Id, out var d) || d.CriterionId != c.Id || !Near(d.ItemPoints, i.Points) ||
                    !double.IsFinite(d.ApprovedWeightedCredit) || d.ApprovedWeightedCredit < 0 ||
                    (d.ApprovedWeightedCredit > possible && !Near(d.ApprovedWeightedCredit, possible))) throw Invalid();
                return new StudentRequirementResultDto(i.Id, i.Requirement, d.ApprovedWeightedCredit, possible, d.Note);
            }).ToArray();
            return new StudentCriterionResultDto(c.Id, c.Title, items.Sum(i => i.ApprovedPoints), max, items);
        }).ToArray();
        if (!Near(criteria.Sum(c => c.ApprovedPoints), review.ApprovedScore)) throw Invalid();
        return new("atomic", review.ApprovedScore, review.MaxScore, review.PublishedGrade, review.PublishedAtUtc,
            version.Id, version.PublishedAtUtc, criteria, review.Note);
    }

    private sealed record JobInfo(Guid Id, Guid DocumentId, Guid AssignmentId, Guid RubricVersionId, AtomicEvaluationStatus Status);
    private sealed record ReviewInfo(Guid JobId, Guid GradeId, int PublishedGrade, double ApprovedScore, double MaxScore, DateTime PublishedAtUtc);
    private sealed record Row(SGS.Domain.Entities.Document Document, JobInfo? Job, Grade? Grade, ReviewInfo? Review, bool Ambiguous);

    private async Task<Row[]> LoadAsync(Guid userId, Guid? assignmentId, Guid? documentId, CancellationToken token)
    {
        var documents = await db.Documents.AsNoTracking().Where(d => d.UserId == userId &&
            (!assignmentId.HasValue || d.AssignmentId == assignmentId.Value) &&
            (!documentId.HasValue || d.Id == documentId.Value))
            .OrderByDescending(d => d.UploadedAt).ThenBy(d => d.Id).ToArrayAsync(token);
        if (documents.Length == 0) return [];
        var ids = documents.Select(d => d.Id).ToArray();
        var jobs = await db.CurrentAtomicEvaluationJobs().AsNoTracking().Where(j => ids.Contains(j.DocumentId))
            .Select(j => new JobInfo(j.Id, j.DocumentId, j.AssignmentId, j.RubricVersionId, j.Status)).ToArrayAsync(token);
        var jobIds = jobs.Select(j => j.Id).ToArray();
        var reviews = await db.AtomicGradeReviews.AsNoTracking().Where(r => jobIds.Contains(r.JobId))
            .Select(r => new ReviewInfo(r.JobId, r.GradeId, r.PublishedGrade, r.ApprovedScore, r.MaxScore, r.PublishedAtUtc)).ToArrayAsync(token);
        // Provisional legacy grades are never read into the public projection.
        var grades = await db.Grades.AsNoTracking().Where(g => ids.Contains(g.DocumentId) && g.IsFinalized).ToArrayAsync(token);
        var jobMap = jobs.ToLookup(j => j.DocumentId);
        var gradeMap = grades.ToLookup(g => g.DocumentId);
        var reviewMap = reviews.ToLookup(r => r.JobId);
        return documents.Select(d =>
        {
            var j = jobMap[d.Id].FirstOrDefault();
            var g = gradeMap[d.Id].FirstOrDefault();
            var r = j is null ? null : reviewMap[j.Id].FirstOrDefault();
            bool ambiguous = jobMap[d.Id].Count() > 1 || gradeMap[d.Id].Count() > 1 ||
                (j is not null && (reviewMap[j.Id].Count() > 1 || j.AssignmentId != d.AssignmentId)) ||
                (g is not null && g.AssignmentId != d.AssignmentId);
            return new Row(d, j, g, r, ambiguous);
        }).ToArray();
    }

    private static StudentSubmissionDto Summarize(Row row)
    {
        var (document, job, grade, review, ambiguous) = row;
        int? published = null;
        string status;
        if (ambiguous) status = "unavailable";
        else if (job is null)
        {
            published = grade is null ? null : grade.EditedGrade ?? grade.GeneratedGrade;
            status = published is >= 0 and <= 100 ? "published" : grade is null ? "submitted" : "unavailable";
        }
        else if (job.Status == AtomicEvaluationStatus.Finalized)
        {
            bool valid = grade is not null && review is not null && review.GradeId == grade.Id &&
                grade.EditedGrade == review.PublishedGrade && review.PublishedGrade is >= 0 and <= 100 &&
                double.IsFinite(review.MaxScore) && review.MaxScore > 0 && double.IsFinite(review.ApprovedScore) &&
                review.ApprovedScore >= 0 && review.ApprovedScore <= review.MaxScore &&
                review.PublishedGrade == (int)Math.Round(review.ApprovedScore / review.MaxScore * 100, MidpointRounding.AwayFromZero);
            status = valid ? "published" : "unavailable";
            if (valid) published = review!.PublishedGrade;
        }
        else if (grade is not null || review is not null) status = "unavailable";
        else status = job.Status switch
        {
            AtomicEvaluationStatus.Queued or AtomicEvaluationStatus.Running or AtomicEvaluationStatus.CancellationRequested => "processing",
            AtomicEvaluationStatus.ReviewRequired => "review",
            AtomicEvaluationStatus.NoScore or AtomicEvaluationStatus.Failed or AtomicEvaluationStatus.Cancelled or AtomicEvaluationStatus.Interrupted => "unfinished",
            _ => "unavailable"
        };
        return new(document.Id, document.AssignmentId, document.FileName, document.UploadedAt, status,
            status == "published" ? published : null, status == "published" ? review?.PublishedAtUtc : null);
    }

    private static bool Near(double a, double b) => double.IsFinite(a) && double.IsFinite(b) &&
        Math.Abs(a - b) <= 1e-8 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    private static InvalidDataException Invalid() => new("Invalid stored student assessment.");
}
