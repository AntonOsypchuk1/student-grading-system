using System.Text.Json;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public sealed class AtomicEvaluationResultService(AppDbContext db, AtomicEvaluationJobService jobs,
    ILogger<AtomicEvaluationResultService> logger)
{
    public async Task<AtomicEvaluationResultDto?> GetAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        // Reuse the status endpoint's current course-membership check before reading large private payloads.
        var status = await jobs.GetAsync(teacherId, jobId, token);
        if (status is null)
        {
            return null;
        }

        if (status.Status is nameof(AtomicEvaluationStatus.Queued) or nameof(AtomicEvaluationStatus.Running)
            or nameof(AtomicEvaluationStatus.CancellationRequested))
        {
            return AtomicEvaluationResultProjection.Empty(status, "pending");
        }

        var job = await db.AtomicEvaluationJobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, token);
        if (job is null)
        {
            return null;
        }

        status = AtomicEvaluationJobService.ToDto(job);
        try
        {
            var version = await db.AtomicRubricVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                v.Id == job.RubricVersionId && v.AssignmentId == job.AssignmentId, token);
            bool manualPublished = job.Status == AtomicEvaluationStatus.Finalized &&
                await db.AtomicGradeReviews.AsNoTracking().AnyAsync(r => r.JobId == jobId && r.CandidateScore == null, token);
            return AtomicEvaluationResultProjection.Create(job, version, manualPublished);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidProtocolBufferException or JsonException or ArgumentException)
        {
            // No document text or model payloads in logs or errors. Fail closed, never synthesize a score.
            logger.LogWarning("Stored atomic evaluation {JobId} failed its read integrity check ({ErrorType}).",
                jobId, ex.GetType().Name);
            return AtomicEvaluationResultProjection.Empty(status, "integrity_error", "stored_result_invalid");
        }
    }
}
