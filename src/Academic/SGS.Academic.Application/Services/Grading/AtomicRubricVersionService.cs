using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

public sealed class AtomicRubricVersionService(AppDbContext db, TeacherAssignmentAccess access)
{
    public async Task<AtomicRubricVersionDto?> PublishAsync(Guid teacherUserId, Guid assignmentId,
        AtomicRubricDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!await access.CanManageAsync(teacherUserId, assignmentId, cancellationToken))
        {
            return null;
        }

        var version = AtomicRubricDefinitionCodec.CreateVersion(assignmentId, teacherUserId, definition);
        db.AtomicRubricVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(version);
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
