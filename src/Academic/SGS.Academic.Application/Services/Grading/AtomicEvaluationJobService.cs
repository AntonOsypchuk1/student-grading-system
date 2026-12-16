using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.Application.Services.Document.Storage;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public enum AtomicEvaluationAdmissionResult { Accepted, Existing, NotFound, Disabled, Conflict, Full }

public sealed record AtomicEvaluationStartResult(AtomicEvaluationAdmissionResult Result,
    AtomicEvaluationJobDto? Job = null);

public sealed partial class AtomicEvaluationJobService(AppDbContext db, TeacherAssignmentAccess access,
    AtomicEvaluationOptions options)
{
    private readonly AppDbContext _db = db;
    private readonly TeacherAssignmentAccess _access = access;
    private readonly AtomicEvaluationOptions _options = options;

    public Task<AtomicEvaluationStartResult> EnqueueAsync(Guid teacherId, Guid documentId,
        Guid rubricVersionId, CancellationToken token) =>
        EnqueueNewAsync(teacherId, documentId, rubricVersionId, null, token);

    public async Task<AtomicEvaluationStartResult> RerunAsync(Guid teacherId, Guid previousJobId, CancellationToken token)
    {
        var previous = await GetAsync(teacherId, previousJobId, token);
        if (previous is null)
        {
            return new(AtomicEvaluationAdmissionResult.NotFound);
        }

        return await EnqueueNewAsync(teacherId, previous.DocumentId, Guid.Empty, previousJobId, token);
    }

    private async Task<AtomicEvaluationStartResult> EnqueueNewAsync(Guid teacherId, Guid documentId,
        Guid rubricVersionId, Guid? previousJobId, CancellationToken token)
    {
        await AtomicEvaluationAdmission.Gate.WaitAsync(token);
        try
        {
            int pending = await CountPendingAsync(token);
            var result = await AdmitAsync(teacherId, documentId, rubricVersionId, null,
                pending < AtomicEvaluationOptions.MaximumPendingJobs, token, previousJobId);
            if (result.Result == AtomicEvaluationAdmissionResult.Accepted)
            {
                await _db.SaveChangesAsync(token);
            }

            return result;
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }

    // The caller holds the single-host admission gate and commits accepted rows.
    private async Task<AtomicEvaluationStartResult> AdmitAsync(Guid teacherId, Guid documentId,
        Guid rubricVersionId, Guid? expectedAssignmentId, bool hasCapacity, CancellationToken token,
        Guid? previousJobId = null)
    {
        var document = await _db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId, token);
        if (document is null || (expectedAssignmentId.HasValue && document.AssignmentId != expectedAssignmentId.Value) ||
            !await _access.CanManageAsync(teacherId, document.AssignmentId, token))
        {
            return new(AtomicEvaluationAdmissionResult.NotFound);
        }

        var existing = await ProjectStatus(_db.CurrentAtomicEvaluationJobs().AsNoTracking()
            .Where(j => j.DocumentId == documentId)).SingleOrDefaultAsync(token);
        if (previousJobId.HasValue)
        {
            var replacement = await ProjectStatus(_db.AtomicEvaluationJobs.AsNoTracking()
                .Where(j => j.DocumentId == documentId && j.PreviousJobId == previousJobId.Value))
                .SingleOrDefaultAsync(token);
            if (replacement is not null)
            {
                return new(AtomicEvaluationAdmissionResult.Existing, replacement);
            }

            if (existing is null || existing.Id != previousJobId.Value ||
                existing.Status is not (nameof(AtomicEvaluationStatus.ReviewRequired) or nameof(AtomicEvaluationStatus.NoScore)
                    or nameof(AtomicEvaluationStatus.Failed) or nameof(AtomicEvaluationStatus.Cancelled)
                    or nameof(AtomicEvaluationStatus.Interrupted)))
            {
                return new(AtomicEvaluationAdmissionResult.Conflict);
            }
        }
        else if (existing is not null)
        {
            return existing.RubricVersionId == rubricVersionId
                ? new(AtomicEvaluationAdmissionResult.Existing, existing)
                : new(AtomicEvaluationAdmissionResult.Conflict);
        }

        if (!_options.Enabled)
        {
            return new(AtomicEvaluationAdmissionResult.Disabled);
        }

        var versions = _db.AtomicRubricVersions.Where(v => v.AssignmentId == document.AssignmentId);
        if (previousJobId.HasValue)
        {
            rubricVersionId = await versions.OrderByDescending(v => v.PublishedAtUtc).ThenByDescending(v => v.Id)
                .Select(v => v.Id).FirstOrDefaultAsync(token);
            if (rubricVersionId == Guid.Empty)
            {
                return new(AtomicEvaluationAdmissionResult.NotFound);
            }
        }
        else if (!await versions.AnyAsync(v => v.Id == rubricVersionId, token))
        {
            return new(AtomicEvaluationAdmissionResult.NotFound);
        }

        // A teacher may have selected a document before the student uploaded a newer attempt.
        var latestDocumentId = await _db.Documents.AsNoTracking()
            .Where(d => d.AssignmentId == document.AssignmentId && d.UserId == document.UserId)
            .OrderByDescending(d => d.UploadedAt).ThenBy(d => d.Id)
            .Select(d => d.Id)
            .FirstOrDefaultAsync(token);
        if (latestDocumentId != documentId)
        {
            return new(AtomicEvaluationAdmissionResult.Conflict);
        }

        if (await _db.Grades.AnyAsync(g => g.DocumentId == documentId, token))
        {
            return new(AtomicEvaluationAdmissionResult.Conflict);
        }

        if (!hasCapacity)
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
            storageId, _options.Model, _options.Provider, _options.MaxTokens, _options.ReviewBudget, previousJobId);
        _db.AtomicEvaluationJobs.Add(job);
        return new(AtomicEvaluationAdmissionResult.Accepted, ToDto(job));
    }

    private Task<int> CountPendingAsync(CancellationToken token) => _db.AtomicEvaluationJobs.CountAsync(j =>
        j.Status == AtomicEvaluationStatus.Queued || j.Status == AtomicEvaluationStatus.Running ||
        j.Status == AtomicEvaluationStatus.CancellationRequested, token);

    private static IQueryable<AtomicEvaluationJobDto> ProjectStatus(IQueryable<AtomicEvaluationJob> jobs) => jobs
        .Select(j => new AtomicEvaluationJobDto(j.Id, j.DocumentId, j.AssignmentId, j.RubricVersionId,
            j.Status.ToString(), j.Model, j.Provider, j.MaxTokens, j.ReviewBudget, j.CreatedAtUtc,
            j.StartedAtUtc, j.FinishedAtUtc, j.ExtractionSnapshotId, j.FailureCode));

    public async Task<AtomicEvaluationJobDto?> GetAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        // Project only small status fields; never load the binary payloads for polling.
        var job = await ProjectStatus(_db.AtomicEvaluationJobs.AsNoTracking().Where(j => j.Id == jobId))
            .SingleOrDefaultAsync(token);
        return job is not null && await _access.CanManageAsync(teacherId, job.AssignmentId, token) ? job : null;
    }

    public async Task<AtomicEvaluationJobDto?> GetByDocumentAsync(Guid teacherId, Guid documentId, CancellationToken token)
    {
        var jobId = await _db.CurrentAtomicEvaluationJobs().AsNoTracking().Where(j => j.DocumentId == documentId)
            .Select(j => (Guid?)j.Id).SingleOrDefaultAsync(token);
        return jobId.HasValue ? await GetAsync(teacherId, jobId.Value, token) : null;
    }

    public async Task<AtomicEvaluationJobDto?> CancelAsync(Guid teacherId, Guid jobId, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            var job = await _db.AtomicEvaluationJobs.SingleOrDefaultAsync(j => j.Id == jobId, token);
            if (job is null || !await _access.CanManageAsync(teacherId, job.AssignmentId, token))
            {
                return null;
            }

            job.RequestCancellation();
            try
            {
                await _db.SaveChangesAsync(token);
                return ToDto(job);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                _db.ChangeTracker.Clear();
            }
        }
    }

    internal static AtomicEvaluationJobDto ToDto(AtomicEvaluationJob j) => new(j.Id, j.DocumentId,
        j.AssignmentId, j.RubricVersionId, j.Status.ToString(), j.Model, j.Provider, j.MaxTokens,
        j.ReviewBudget, j.CreatedAtUtc, j.StartedAtUtc, j.FinishedAtUtc, j.ExtractionSnapshotId, j.FailureCode);
}
