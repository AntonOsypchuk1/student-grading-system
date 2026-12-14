using Microsoft.EntityFrameworkCore;
using SGS.DbContext.Data;
using SGS.Domain.Enums;

namespace SGS.Application.Services.Grading;

public sealed class TeacherAssignmentAccess(AppDbContext db)
{
    public Task<bool> CanManageCourseAsync(Guid teacherUserId, Guid courseId, CancellationToken cancellationToken = default) =>
        db.Courses.AnyAsync(c => c.Id == courseId &&
            c.Teachers.Any(t => t.UserId == teacherUserId && t.User.Role == UserRole.Teacher), cancellationToken);

    // The JWT identifies a User, not a Teacher profile. Check current membership and role in the DB.
    public Task<bool> CanManageAsync(Guid teacherUserId, Guid assignmentId, CancellationToken cancellationToken = default) =>
        db.Assignments.AnyAsync(a => a.Id == assignmentId &&
            a.Course.Teachers.Any(t => t.UserId == teacherUserId && t.User.Role == UserRole.Teacher), cancellationToken);
}
