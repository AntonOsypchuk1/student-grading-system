using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public enum AtomicEvaluationBatchOutcome { Accepted, Existing, Invalid, NotFound, Conflict, Disabled }

public sealed record AtomicEvaluationBatchStartResult(AtomicEvaluationBatchOutcome Outcome,
    AtomicEvaluationBatchDto? Batch = null);

public sealed partial class AtomicEvaluationJobService
{
    public const int MaximumBatchDocuments = 50;

    // Persist only immutable admission outcomes, never a stale copy of execution status or model output.
    private sealed record BatchEntry(Guid DocumentId, AtomicEvaluationAdmissionResult Admission, Guid? JobId);

    public async Task<AtomicEvaluationBatchStartResult> EnqueueBatchAsync(Guid teacherId,
        StartAtomicEvaluationBatchCommand command, CancellationToken token)
    {
        if (command.BatchId == Guid.Empty || command.AssignmentId == Guid.Empty ||
            command.RubricVersionId == Guid.Empty || command.DocumentIds is not { Count: > 0 and <= MaximumBatchDocuments } ||
            command.DocumentIds.Any(id => id == Guid.Empty) || command.DocumentIds.Distinct().Count() != command.DocumentIds.Count)
        {
            return new(AtomicEvaluationBatchOutcome.Invalid);
        }

        // Snapshot input before awaiting the gate. Order matters: earlier entries get capacity first.
        Guid[] ids = command.DocumentIds.ToArray();
        await AtomicEvaluationAdmission.Gate.WaitAsync(token);
        try
        {
            if (!await _access.CanManageAsync(teacherId, command.AssignmentId, token))
            {
                return new(AtomicEvaluationBatchOutcome.NotFound);
            }

            var existing = await _db.AtomicEvaluationBatches.AsNoTracking()
                .SingleOrDefaultAsync(b => b.Id == command.BatchId, token);
            if (existing is not null)
            {
                if (existing.RequestedByUserId != teacherId || existing.AssignmentId != command.AssignmentId)
                {
                    return new(AtomicEvaluationBatchOutcome.NotFound);
                }

                if (existing.RubricVersionId != command.RubricVersionId ||
                    !ReadEntries(existing).Select(e => e.DocumentId).SequenceEqual(ids))
                {
                    return new(AtomicEvaluationBatchOutcome.Conflict);
                }

                return new(AtomicEvaluationBatchOutcome.Existing, await ProjectBatchAsync(existing, token));
            }

            if (!await _db.AtomicRubricVersions.AnyAsync(v => v.Id == command.RubricVersionId &&
                    v.AssignmentId == command.AssignmentId, token))
            {
                return new(AtomicEvaluationBatchOutcome.NotFound);
            }

            if (!_options.Enabled)
            {
                return new(AtomicEvaluationBatchOutcome.Disabled);
            }

            int remaining = Math.Max(0, AtomicEvaluationOptions.MaximumPendingJobs - await CountPendingAsync(token));
            var entries = new List<BatchEntry>(ids.Length);
            foreach (Guid documentId in ids)
            {
                var result = await AdmitAsync(teacherId, documentId, command.RubricVersionId,
                    command.AssignmentId, remaining > 0, token);
                if (result.Result == AtomicEvaluationAdmissionResult.Accepted)
                {
                    remaining--;
                }

                entries.Add(new(documentId, result.Result, result.Job?.Id));
            }

            var batch = new AtomicEvaluationBatch(command.BatchId, command.AssignmentId, command.RubricVersionId,
                teacherId, JsonSerializer.Serialize(entries));
            _db.AtomicEvaluationBatches.Add(batch);
            // One relational SaveChanges transaction: receipt and all new jobs commit together.
            await _db.SaveChangesAsync(token);
            return new(AtomicEvaluationBatchOutcome.Accepted, await ProjectBatchAsync(batch, token));
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }

    public async Task<AtomicEvaluationBatchDto?> GetBatchAsync(Guid teacherId, Guid batchId, CancellationToken token)
    {
        var batch = await GetAuthorizedBatchAsync(teacherId, batchId, token);
        return batch is null ? null : await ProjectBatchAsync(batch, token);
    }

    public async Task<IReadOnlyList<AtomicEvaluationBatchSummaryDto>?> ListBatchesAsync(Guid teacherId,
        Guid assignmentId, CancellationToken token)
    {
        if (!await _access.CanManageAsync(teacherId, assignmentId, token))
        {
            return null;
        }

        return await _db.AtomicEvaluationBatches.AsNoTracking()
            .Where(b => b.AssignmentId == assignmentId && b.RequestedByUserId == teacherId)
            .OrderByDescending(b => b.CreatedAtUtc).ThenBy(b => b.Id).Take(20)
            .Select(b => new AtomicEvaluationBatchSummaryDto(b.Id, b.RubricVersionId, b.CreatedAtUtc))
            .ToListAsync(token);
    }

    public async Task<AtomicEvaluationBatchDto?> CancelBatchAsync(Guid teacherId, Guid batchId, CancellationToken token)
    {
        var batch = await GetAuthorizedBatchAsync(teacherId, batchId, token);
        if (batch is null)
        {
            return null;
        }

        // Never cancel jobs reused from another batch or individual admission. Completed grades stay intact.
        var projection = await ProjectBatchAsync(batch, token);
        foreach (var entry in projection.Entries.Where(e => e.Admission == nameof(AtomicEvaluationAdmissionResult.Accepted) &&
                     (e.Job?.Status is nameof(AtomicEvaluationStatus.Queued) or nameof(AtomicEvaluationStatus.Running))))
        {
            // Existing cancellation semantics handle a concurrent worker claim or completion.
            await CancelAsync(teacherId, entry.Job!.Id, token);
        }

        return await GetBatchAsync(teacherId, batchId, token);
    }

    private async Task<AtomicEvaluationBatch?> GetAuthorizedBatchAsync(Guid teacherId, Guid batchId, CancellationToken token)
    {
        var batch = await _db.AtomicEvaluationBatches.AsNoTracking()
            .SingleOrDefaultAsync(b => b.Id == batchId && b.RequestedByUserId == teacherId, token);
        return batch is not null && await _access.CanManageAsync(teacherId, batch.AssignmentId, token) ? batch : null;
    }

    private static BatchEntry[] ReadEntries(AtomicEvaluationBatch batch) =>
        JsonSerializer.Deserialize<BatchEntry[]>(batch.EntriesJson)
        ?? throw new InvalidDataException("Missing batch admission receipt.");

    private async Task<AtomicEvaluationBatchDto> ProjectBatchAsync(AtomicEvaluationBatch batch, CancellationToken token)
    {
        var entries = ReadEntries(batch);
        var ids = entries.Where(e => e.JobId.HasValue).Select(e => e.JobId!.Value).ToArray();
        var jobs = await ProjectStatus(_db.AtomicEvaluationJobs.AsNoTracking().Where(j => ids.Contains(j.Id) &&
            j.AssignmentId == batch.AssignmentId && j.RubricVersionId == batch.RubricVersionId))
            .ToDictionaryAsync(j => j.Id, token);
        var rows = entries.Select(e => new AtomicEvaluationBatchEntryDto(e.DocumentId, e.Admission.ToString(),
            e.JobId is Guid id && jobs.TryGetValue(id, out var job) && job.DocumentId == e.DocumentId ? job : null)).ToArray();
        int accepted = entries.Count(e => e.Admission == AtomicEvaluationAdmissionResult.Accepted);
        int existing = entries.Count(e => e.Admission == AtomicEvaluationAdmissionResult.Existing);
        int active = rows.Count(e => e.Job?.Status is nameof(AtomicEvaluationStatus.Queued) or
            nameof(AtomicEvaluationStatus.Running) or nameof(AtomicEvaluationStatus.CancellationRequested));
        int review = rows.Count(e => e.Job?.Status == nameof(AtomicEvaluationStatus.ReviewRequired));
        int finalized = rows.Count(e => e.Job?.Status == nameof(AtomicEvaluationStatus.Finalized));
        int unsuccessful = rows.Count(e => e.Job?.Status is nameof(AtomicEvaluationStatus.NoScore) or
            nameof(AtomicEvaluationStatus.Failed) or nameof(AtomicEvaluationStatus.Cancelled) or nameof(AtomicEvaluationStatus.Interrupted));
        int missing = accepted + existing - rows.Count(e => e.Job is not null);
        return new(batch.Id, batch.AssignmentId, batch.RubricVersionId, batch.CreatedAtUtc, accepted, existing,
            entries.Length - accepted - existing, active, review, finalized, unsuccessful, missing, accepted * 2, rows);
    }
}
