using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public sealed class AtomicRubricVersionService(AppDbContext db, TeacherAssignmentAccess access)
{
    public async Task<AtomicRubricVersionDto?> PublishAsync(Guid teacherUserId, Guid assignmentId,
        AtomicRubricDefinition definition, CancellationToken cancellationToken, Guid? publicationId = null)
    {
        if (!await access.CanManageAsync(teacherUserId, assignmentId, cancellationToken))
            return null;

        if (publicationId == Guid.Empty)
            throw new ArgumentException("A publication ID cannot be empty.");

        // The caller-provided operation ID is also the immutable version's primary key.
        var proposed = AtomicRubricDefinitionCodec.CreateVersion(assignmentId, teacherUserId, definition, publicationId);
        if (publicationId.HasValue && await FindVersionAsync(proposed.Id, cancellationToken) is { } prior)
            return Replay(prior, proposed);

        db.AtomicRubricVersions.Add(proposed);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ToDto(proposed);
        }
        catch (DbUpdateException) when (publicationId.HasValue)
        {
            // Concurrent retries may both reach the insert. The primary key allows only one.
            db.Entry(proposed).State = EntityState.Detached;
            var existing = await FindVersionAsync(proposed.Id, cancellationToken);
            if (existing is null) throw;
            return Replay(existing, proposed);
        }
    }

    private Task<AtomicRubricVersion?> FindVersionAsync(Guid id, CancellationToken cancellationToken) =>
        db.AtomicRubricVersions.AsNoTracking().SingleOrDefaultAsync(version => version.Id == id, cancellationToken);

    private static AtomicRubricVersionDto Replay(AtomicRubricVersion existing, AtomicRubricVersion proposed)
    {
        if (existing.AssignmentId != proposed.AssignmentId ||
            existing.PublishedByUserId != proposed.PublishedByUserId ||
            existing.DefinitionSha256 != proposed.DefinitionSha256)
            throw new RubricPublicationConflictException();

        return ToDto(existing);
    }

    public async Task<IReadOnlyList<AtomicRubricVersionSummaryDto>?> ListAsync(Guid teacherUserId,
        Guid assignmentId, CancellationToken cancellationToken = default)
    {
        if (!await access.CanManageAsync(teacherUserId, assignmentId, cancellationToken))
        {
            return null;
        }

        return await db.AtomicRubricVersions.AsNoTracking()
            .Where(v => v.AssignmentId == assignmentId)
            .OrderByDescending(v => v.PublishedAtUtc).ThenByDescending(v => v.Id)
            .Take(50)
            .Select(v => new AtomicRubricVersionSummaryDto(v.Id, v.AssignmentId, v.PublishedByUserId,
                v.PublishedAtUtc, v.DefinitionFormat, v.DefinitionSha256))
            .ToListAsync(cancellationToken);
    }

    public async Task<AtomicRubricVersionDto?> GetAsync(Guid teacherUserId, Guid assignmentId, Guid versionId,
        CancellationToken cancellationToken = default)
    {
        if (!await access.CanManageAsync(teacherUserId, assignmentId, cancellationToken))
        {
            return null;
        }

        var version = await db.AtomicRubricVersions.AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == versionId && v.AssignmentId == assignmentId, cancellationToken);
        return version is null ? null : ToDto(version);
    }

    private static AtomicRubricVersionDto ToDto(AtomicRubricVersion version) => new(
        version.Id, version.AssignmentId, version.PublishedByUserId, version.PublishedAtUtc,
        version.DefinitionFormat, version.DefinitionSha256, AtomicRubricDefinitionCodec.Read(version));
}

public sealed class RubricPublicationConflictException()
    : Exception("This publication ID was already used for a different rubric.")
{
}
