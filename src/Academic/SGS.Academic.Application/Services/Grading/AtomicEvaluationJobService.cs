using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.Application.Services.Document.Storage;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public enum AtomicEvaluationAdmissionResult { Accepted, Existing, NotFound, Disabled, Conflict, Full }

public sealed record AtomicEvaluationStartResult(AtomicEvaluationAdmissionResult Result,
    AtomicEvaluationJobDto? Job = null);

public sealed class AtomicEvaluationJobService(AppDbContext db, TeacherAssignmentAccess access,
    AtomicEvaluationOptions options)
{
    public async Task<AtomicEvaluationStartResult> EnqueueAsync(Guid teacherId, Guid documentId,
        Guid rubricVersionId, CancellationToken token)
    {
        await AtomicEvaluationAdmission.Gate.WaitAsync(token);
        try
        {
            var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId, token);
            if (document is null || !await access.CanManageAsync(teacherId, document.AssignmentId, token))
            {
                return new(AtomicEvaluationAdmissionResult.NotFound);
            }

            var existing = await db.AtomicEvaluationJobs.AsNoTracking()
                .SingleOrDefaultAsync(j => j.DocumentId == documentId, token);
            if (existing is not null)
            {
                return existing.RubricVersionId == rubricVersionId
                    ? new(AtomicEvaluationAdmissionResult.Existing, ToDto(existing))
                    : new(AtomicEvaluationAdmissionResult.Conflict);
            }

            if (!options.Enabled)
            {
                return new(AtomicEvaluationAdmissionResult.Disabled);
            }

            if (!await db.AtomicRubricVersions.AnyAsync(v => v.Id == rubricVersionId &&
                    v.AssignmentId == document.AssignmentId, token))
            {
                return new(AtomicEvaluationAdmissionResult.NotFound);
            }

            // Existing grades are not silently superseded. Explicit regrading is a later workflow.
            if (await db.Grades.AnyAsync(g => g.DocumentId == documentId, token))
            {
                return new(AtomicEvaluationAdmissionResult.Conflict);
            }

            if (await db.AtomicEvaluationJobs.CountAsync(j => j.Status == AtomicEvaluationStatus.Queued ||
                    j.Status == AtomicEvaluationStatus.Running || j.Status == AtomicEvaluationStatus.CancellationRequested,
                    token) >= AtomicEvaluationOptions.MaximumPendingJobs)
            {
                return new(AtomicEvaluationAdmissionResult.Full);
            }

            string storageId;
            try
            {
                storageId = RemoteStorageReference.GetId(document.FilePath);
            }
            catch (InvalidDataException)
            {
                return new(AtomicEvaluationAdmissionResult.Conflict);
            }

            if (!string.Equals(Path.GetExtension(document.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                return new(AtomicEvaluationAdmissionResult.Conflict);
            }

            var job = new AtomicEvaluationJob(documentId, document.AssignmentId, rubricVersionId, teacherId,
                storageId, options.Model, options.Provider, options.MaxTokens, options.ReviewBudget);
            db.AtomicEvaluationJobs.Add(job);
            await db.SaveChangesAsync(token);
            return new(AtomicEvaluationAdmissionResult.Accepted, ToDto(job));
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }

    public async Task<AtomicEvaluationJobDto?> GetAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        // Project only small status fields; never load the binary payloads for polling.
        var job = await db.AtomicEvaluationJobs.AsNoTracking().Where(j => j.Id == jobId)
            .Select(j => new AtomicEvaluationJobDto(j.Id, j.DocumentId, j.AssignmentId, j.RubricVersionId,
                j.Status.ToString(), j.Model, j.Provider, j.MaxTokens, j.ReviewBudget, j.CreatedAtUtc,
                j.StartedAtUtc, j.FinishedAtUtc, j.ExtractionSnapshotId, j.FailureCode))
            .SingleOrDefaultAsync(token);
        return job is not null && await access.CanManageAsync(teacherId, job.AssignmentId, token) ? job : null;
    }

    public async Task<AtomicEvaluationJobDto?> GetByDocumentAsync(Guid teacherId, Guid documentId, CancellationToken token)
    {
        var jobId = await db.AtomicEvaluationJobs.AsNoTracking().Where(j => j.DocumentId == documentId)
            .Select(j => (Guid?)j.Id).SingleOrDefaultAsync(token);
        return jobId.HasValue ? await GetAsync(teacherId, jobId.Value, token) : null;
    }

    public async Task<AtomicEvaluationJobDto?> CancelAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            var job = await db.AtomicEvaluationJobs.SingleOrDefaultAsync(j => j.Id == jobId, token);
            if (job is null || !await access.CanManageAsync(teacherId, job.AssignmentId, token))
            {
                return null;
            }

            job.RequestCancellation();
            try
            {
                await db.SaveChangesAsync(token);
                return ToDto(job);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    internal static AtomicEvaluationJobDto ToDto(AtomicEvaluationJob j) => new(j.Id, j.DocumentId,
        j.AssignmentId, j.RubricVersionId, j.Status.ToString(), j.Model, j.Provider, j.MaxTokens,
        j.ReviewBudget, j.CreatedAtUtc, j.StartedAtUtc, j.FinishedAtUtc, j.ExtractionSnapshotId, j.FailureCode);
}
