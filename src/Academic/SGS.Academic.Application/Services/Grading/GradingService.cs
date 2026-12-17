using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Models;
using SGS.Domain.Entities;
using SGS.DbContext.Repositories.UnitOfWork;

namespace SGS.Application.Services.Grading;

public class GradingService(
    IUnitOfWork unitOfWork,
    ILogger<GradingService> logger)
    : BaseService(unitOfWork, logger), IGradingService
{
    public async Task<Result<IEnumerable<GradingResultDto>>> GetGradingResultsByAssignmentAsync(Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving grading results for assignment ID: {AssignmentId}", assignmentId);

        try
        {
            var assignment = await UnitOfWork.Assignments.GetByIdAsync(assignmentId, cancellationToken);
            if (assignment == null)
            {
                Logger.LogWarning("Assignment not found with ID: {AssignmentId}", assignmentId);
                throw new Exception("Assignment not found.");
            }

            var students = new List<Student>();
            foreach (var link in assignment.AssignmentGroups)
            {
                var group = await UnitOfWork.StudentsGroups.GetByIdAsync(link.GroupId, cancellationToken);
                if (group is not null)
                    students.AddRange(group.Students);
            }

            var gradingResults = await BuildResultsAsync(assignmentId,
                students.DistinctBy(s => s.Id), cancellationToken);

            Logger.LogInformation("Retrieved grading results for {Count} students in assignment ID: {AssignmentId}", 
                gradingResults.Count, assignmentId);
            return Result<IEnumerable<GradingResultDto>>.Success(gradingResults);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving grading results for assignment ID: {AssignmentId}", assignmentId);
            return Result<IEnumerable<GradingResultDto>>.Failure($"Failed to retrieve grading results: {ex.Message}");
        }
    }

    public async Task<Result<CourseGradingDto?>> GetCourseGradebookAsync(Guid courseId, Guid? groupId,
        CancellationToken cancellationToken = default)
    {
        var course = await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken);
        if (course is null) return Result<CourseGradingDto?>.Success(null);

        var groups = (await UnitOfWork.StudentsGroups.GetByCourseIdAsync(courseId, cancellationToken))
            .Where(group => groupId is null || group.Id == groupId)
            .ToDictionary(group => group.Id);
        if (groupId.HasValue && !groups.ContainsKey(groupId.Value))
            return Result<CourseGradingDto?>.Success(null);

        var students = groups.Values.SelectMany(group => group.Students)
            .OrderBy(student => student.Id)
            .DistinctBy(student => student.UserId)
            .OrderBy(student => student.User.FullName)
            .ToList();
        var gradebook = new CourseGradingDto
        {
            CourseId = course.Id,
            CourseName = course.Title,
            GroupId = groupId ?? Guid.Empty,
            GroupName = groupId.HasValue ? groups[groupId.Value].Name : string.Empty,
            Students = students.Select(student => new CourseGradebookStudentDto(student.Id, student.User.FullName))
                .ToList()
        };
        var assignments = await UnitOfWork.Assignments.GetByCourseIdAsync(courseId, cancellationToken);
        foreach (var assignment in assignments.OrderBy(item => item.DueDate).ThenBy(item => item.Id))
        {
            var matchingGroups = assignment.AssignmentGroups.Where(link => groups.ContainsKey(link.GroupId)).ToList();
            if (matchingGroups.Count == 0 && groupId.HasValue) continue;

            var eligibleUserIds = matchingGroups.SelectMany(link => groups[link.GroupId].Students)
                .Select(student => student.UserId).ToHashSet();
            var results = await BuildResultsAsync(assignment.Id,
                students.Where(student => eligibleUserIds.Contains(student.UserId)), cancellationToken);
            gradebook.AssignmentResults.Add(assignment.ToGradingDto(results));
        }

        return Result<CourseGradingDto?>.Success(gradebook);
    }

    private async Task<List<GradingResultDto>> BuildResultsAsync(Guid assignmentId,
        IEnumerable<Student> students, CancellationToken cancellationToken)
    {
        var roster = students.ToList();
        if (roster.Count == 0) return [];

        var latestDocuments = (await UnitOfWork.Documents.GetDocumentsByAssignmentIdAsync(assignmentId, cancellationToken))
            .OrderByDescending(document => document.UploadedAt)
            .ThenByDescending(document => document.Id)
            .DistinctBy(document => document.UserId)
            .ToDictionary(document => document.UserId);
        var grades = (await UnitOfWork.Grades.GetByAssignmentIdAsync(assignmentId, cancellationToken))
            .ToLookup(grade => grade.DocumentId);

        return roster.Select(student =>
        {
            var document = latestDocuments.GetValueOrDefault(student.UserId);
            var grade = document is null ? null : grades[document.Id].FirstOrDefault();
            return student.ToGradingResult(assignmentId, document, grade, grade?.Id ?? Guid.NewGuid());
        }).ToList();
    }

}
