using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Enums;

namespace SGS.Application.Services.Grading;

// Legacy endpoints still exist for teacher workflows and backwards compatibility.
// Always derive the actor from authentication, never from the submitted user ID.
public sealed class SubmissionAccess(AppDbContext db, TeacherAssignmentAccess teachers, StudentSubmissionService students)
{
    public Task<bool> IsStudentAsync(Guid userId, CancellationToken token) => students.IsStudentAsync(userId, token);

    public Task<bool> CanManageAssignmentAsync(Guid userId, Guid assignmentId, CancellationToken token) =>
        teachers.CanManageAsync(userId, assignmentId, token);

    public Task<bool> CanReadDocumentAsync(Guid userId, Guid documentId, CancellationToken token) =>
        db.Documents.AnyAsync(d => d.Id == documentId &&
            ((d.UserId == userId && d.User.Role == UserRole.Student) ||
             d.Assignment.Course.Teachers.Any(t => t.UserId == userId && t.User.Role == UserRole.Teacher)), token);

    public Task<bool> CanManageDocumentAsync(Guid userId, Guid documentId, CancellationToken token) =>
        db.Documents.AnyAsync(d => d.Id == documentId &&
            d.Assignment.Course.Teachers.Any(t => t.UserId == userId && t.User.Role == UserRole.Teacher), token);

    public Task<bool> CanManageGradeAsync(Guid userId, Guid gradeId, CancellationToken token) =>
        db.Grades.AnyAsync(g => g.Id == gradeId &&
            g.Assignment.Course.Teachers.Any(t => t.UserId == userId && t.User.Role == UserRole.Teacher), token);

    public Task<bool> CanManageAnalysisAsync(Guid userId, Guid analysisId, CancellationToken token) =>
        db.AnalysisResults.AnyAsync(a => a.Id == analysisId &&
            a.Document.Assignment.Course.Teachers.Any(t => t.UserId == userId && t.User.Role == UserRole.Teacher), token);

    public Task<bool> CanReadStudentAssignmentAsync(Guid userId, Guid assignmentId, CancellationToken token) =>
        students.CanReadAssignmentAsync(userId, assignmentId, token);

    public async Task<IEnumerable<DocumentDto>> FilterTeacherDocumentsAsync(Guid teacherId, IEnumerable<DocumentDto> documents,
        CancellationToken token)
    {
        var ids = await db.Assignments.Where(a => a.Course.Teachers.Any(t => t.UserId == teacherId && t.User.Role == UserRole.Teacher))
            .Select(a => a.Id).ToListAsync(token);
        var allowed = ids.ToHashSet();
        return documents.Where(d => allowed.Contains(d.AssignmentId)).ToArray();
    }

    // Old student metadata routes do not carry grade authority. Keep them compatible for document
    // metadata but require the student projection for grades (including legacy published grades).
    public static DocumentDto StudentMetadata(DocumentDto document)
    {
        document.Grade = null;
        document.IsFinalized = null;
        return document;
    }
}
