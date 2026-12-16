using System.Text.Json;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public enum AtomicReviewOutcome { Published, NotFound, Invalid, Conflict }
public sealed record AtomicReviewResult(AtomicReviewOutcome Outcome, AtomicGradeReviewDto? Review = null,
    string? Error = null);

public sealed class AtomicGradeReviewService(AppDbContext db, TeacherAssignmentAccess access,
    ILogger<AtomicGradeReviewService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AtomicGradeReviewDto?> GetAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        var assignmentId = await db.AtomicEvaluationJobs.AsNoTracking().Where(j => j.Id == jobId)
            .Select(j => (Guid?)j.AssignmentId).SingleOrDefaultAsync(token);
        if (!assignmentId.HasValue || !await access.CanManageAsync(teacherId, assignmentId.Value, token))
        {
            return null;
        }

        var review = await db.AtomicGradeReviews.AsNoTracking().SingleOrDefaultAsync(r => r.JobId == jobId, token);
        return review is null ? null : ToDto(review);
    }

    public async Task<AtomicReviewResult> FinalizeAsync(Guid teacherId, Guid jobId,
        FinalizeAtomicEvaluationCommand command, CancellationToken token)
    {
        if (command is null)
        {
            return new(AtomicReviewOutcome.Invalid, Error: "Supply a grading decision for every rubric item.");
        }

        // Same single-host gate as admission, document deletion and the legacy grading route.
        await AtomicEvaluationAdmission.Gate.WaitAsync(token);
        try
        {
            var job = await db.AtomicEvaluationJobs.SingleOrDefaultAsync(j => j.Id == jobId, token);
            if (job is null || !await access.CanManageAsync(teacherId, job.AssignmentId, token))
            {
                return new(AtomicReviewOutcome.NotFound);
            }

            bool manual = command.Manual;
            if ((manual ? !job.CanFinalizeManually() : job.Status != AtomicEvaluationStatus.ReviewRequired) ||
                await db.AtomicEvaluationJobs.AnyAsync(j => j.PreviousJobId == jobId, token) ||
                await db.AtomicGradeReviews.AnyAsync(r => r.JobId == jobId, token) ||
                await db.Grades.AnyAsync(g => g.DocumentId == job.DocumentId, token))
            {
                return new(AtomicReviewOutcome.Conflict, Error: "The job cannot be finalized or already has a published grade.");
            }

            var version = await db.AtomicRubricVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                v.Id == job.RubricVersionId && v.AssignmentId == job.AssignmentId, token);
            AtomicEvaluationResultDto result;
            try
            {
                result = AtomicEvaluationResultProjection.Create(job, version);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidProtocolBufferException or JsonException or ArgumentException)
            {
                logger.LogWarning("Atomic review {JobId} rejected invalid stored artifacts ({ErrorType}).", jobId, ex.GetType().Name);
                return new(AtomicReviewOutcome.Conflict, Error: "Stored evaluation is invalid.");
            }

            if (result.Rubric is null || (manual ? result.Availability != "manual" :
                    result.Availability != "available" || result.Verified is null))
            {
                return new(AtomicReviewOutcome.Conflict, Error: "No rubric or reviewable evaluation is available.");
            }

            IReadOnlyList<AtomicReviewedItemDto> decisions;
            double approved;
            try
            {
                (decisions, approved) = Resolve(result.Rubric.Definition, result.Verified, result.Verification, command);
            }
            catch (ArgumentException ex)
            {
                return new(AtomicReviewOutcome.Invalid, Error: ex.Message);
            }

            // The old gradebook is an integer percentage. Keep exact rubric-scale values in the
            // review; round the normalized percentage once, only at the compatibility boundary.
            double maxScore = result.Rubric.Definition.MaxScore;
            double? candidate = result.Verified?.CandidateScore;
            int? generated = candidate.HasValue ? Percentage(candidate.Value, maxScore) : null;
            int published = Percentage(approved, maxScore);
            var grade = new Grade
            {
                Id = Guid.NewGuid(), DocumentId = job.DocumentId, AssignmentId = job.AssignmentId,
                GeneratedGrade = generated, EditedGrade = published, IsFinalized = true
            };
            var review = new AtomicGradeReview(job.Id, grade.Id, teacherId, candidate,
                approved, maxScore, published, JsonSerializer.Serialize(decisions, JsonOptions), command.Note);
            db.Grades.Add(grade);
            // Compatibility with the existing result lookup. This is a system status message,
            // not a fabricated model summary; the detailed evidence stays in the atomic result.
            db.AnalysisResults.Add(new AnalysisResults
            {
                Id = Guid.NewGuid(), DocumentId = job.DocumentId, GradeId = grade.Id,
                GeneratedSummary = manual ? "Graded manually by the teacher using the published rubric."
                    : "Atomic evaluation reviewed and finalized by a teacher. See the atomic evaluation for the detailed judgments.",
                CreatedAt = review.PublishedAtUtc, IsApproved = true
            });
            db.AtomicGradeReviews.Add(review);
            job.MarkFinalized(manual);
            // One SaveChanges transaction: the grade, audit record, compatibility result and
            // finalized job status either all commit or none do. No model or extraction RPC.
            try
            {
                await db.SaveChangesAsync(token);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new(AtomicReviewOutcome.Conflict, Error: "The evaluation changed. Reload before continuing.");
            }

            return new(AtomicReviewOutcome.Published, ToDto(review));
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }

    private static (IReadOnlyList<AtomicReviewedItemDto>, double) Resolve(AtomicRubricDefinition rubric,
        AtomicEvaluationPassDto? pass, AtomicVerificationDto? verification, FinalizeAtomicEvaluationCommand command)
    {
        if (command.Decisions is null || command.Decisions.Count is < 1 or > 100 ||
            !ValidNote(command.Note, 2000))
        {
            throw new ArgumentException("Supply explicit decisions for all rubric items and a valid optional review note.");
        }

        var byId = new Dictionary<string, AtomicReviewItemCommand>(StringComparer.Ordinal);
        foreach (var decision in command.Decisions)
        {
            if (decision is null || string.IsNullOrWhiteSpace(decision.ItemId) || decision.ItemId.Length > 128 ||
                decision.AwardCredit.HasValue == decision.Points.HasValue ||
                !ValidNote(decision.Note, 1000) || !byId.TryAdd(decision.ItemId, decision))
            {
                throw new ArgumentException("Each decision requires a unique rubric item ID and an explicit credit decision.");
            }
        }

        if (!byId.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(rubric.Criteria.SelectMany(c => c.Items).Select(i => i.Id)))
        {
            throw new ArgumentException("A decision is required for every frozen rubric item, without unknown items.");
        }

        var decisions = new List<AtomicReviewedItemDto>();
        double approved = 0;
        double weight = rubric.Criteria.Sum(c => c.Weight);
        foreach (var criterion in rubric.Criteria)
        {
            var aiCriterion = pass?.Criteria.Single(c => c.Id == criterion.Id);
            double criterionCredit = rubric.MaxScore * (criterion.Weight / weight);
            foreach (var item in criterion.Items)
            {
                var ai = aiCriterion?.Items.Single(i => i.Judgment.ItemId == item.Id);
                var decision = byId[item.Id];
                double maximum = criterionCredit * (item.Points / criterion.MaxScore);
                double credit = decision.Points ?? (decision.AwardCredit == true ? maximum : 0);
                if (!double.IsFinite(credit) || credit < 0 || (credit > maximum && !SameCredit(credit, maximum)))
                {
                    throw new ArgumentException("Reviewed points must be between zero and the weighted item maximum.");
                }

                credit = Math.Min(credit, maximum);
                bool supported = string.Equals(ai?.EffectiveState, "Supported", StringComparison.OrdinalIgnoreCase);
                bool contradicted = string.Equals(ai?.EffectiveState, "Contradicted", StringComparison.OrdinalIgnoreCase);
                // The reviewer may use the original PDF, not only machine-extracted fragments.
                // Require an explanation for changed or uncertain decisions and unresolved citations.
                if ((ai is null || !supported && !contradicted || !SameCredit(credit, supported ? maximum : 0) || !string.IsNullOrEmpty(ai.Issue) ||
                    ai.Judgment.UnresolvedEvidenceIds.Count > 0 || ai.Judgment.DistinctProof is { ReferenceResolved: false } ||
                    verification?.DisputedItemIds.Contains(item.Id, StringComparer.Ordinal) == true) &&
                    string.IsNullOrWhiteSpace(decision.Note))
                {
                    throw new ArgumentException("Explain every changed or uncertain atomic decision, including unresolved evidence.");
                }

                approved += credit;
                decisions.Add(new(criterion.Id, item.Id, ai?.EffectiveState, credit > 0, item.Points, credit, decision.Note));
            }
        }

        if (!double.IsFinite(approved) || approved < 0 || approved / rubric.MaxScore > 1 + 1e-9)
        {
            throw new ArgumentException("The reviewed score is outside the frozen rubric scale.");
        }

        return (decisions, Math.Min(approved, rubric.MaxScore));
    }

    private static bool SameCredit(double left, double right) =>
        Math.Abs(left - right) <= 1e-8 * Math.Max(Math.Abs(left), Math.Abs(right));

    private static bool ValidNote(string? note, int limit) => note is null || (note.Length <= limit && !note.Contains('\0'));

    private static int Percentage(double score, double maxScore) =>
        (int)Math.Round(Math.Clamp(score / maxScore, 0, 1) * 100, MidpointRounding.AwayFromZero);

    private static AtomicGradeReviewDto ToDto(AtomicGradeReview review) => new(review.Id, review.JobId,
        review.GradeId, review.ReviewedByUserId, review.PublishedAtUtc, review.CandidateScore,
        review.ApprovedScore, review.MaxScore, review.PublishedGrade,
        JsonSerializer.Deserialize<AtomicReviewedItemDto[]>(review.DecisionsJson, JsonOptions)
            ?? throw new InvalidDataException("Missing teacher decisions."), review.Note);
}
