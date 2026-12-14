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
    public async Task<Result<AnalysisResultDto?>> EditGradeAsync(EditGradeCommand command,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Editing grade with ID: {GradeId}", command.GradeId);

            try
            {
                var grade = await UnitOfWork.Grades.GetByIdAsync(command.GradeId, cancellationToken);
                if (grade == null)
                {
                    Logger.LogWarning("Grade not found with ID: {GradeId}", command.GradeId);
                    throw new Exception("Grade not found.");
                }

                grade.EditedGrade = command.EditedGrade;
                grade.IsFinalized = command.IsFinalized;
                UnitOfWork.Grades.Update(grade);
                await UnitOfWork.SaveChangesAsync(cancellationToken);
                Logger.LogInformation("Updated grade ID: {GradeId} with edited grade: {EditedGrade}",
                    grade.Id, grade.EditedGrade);

                var analysisResults =
                    await UnitOfWork.AnalysisResults.GetByDocumentIdAsync(grade.DocumentId, cancellationToken);
                var analysisResult = analysisResults?.FirstOrDefault();
                if (analysisResult == null)
                {
                    Logger.LogWarning("Analysis result not found for document ID: {DocumentId}", grade.DocumentId);
                    throw new Exception("Analysis result not found.");
                }

                return Result<AnalysisResultDto?>.Success(analysisResult.ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error editing grade with ID: {GradeId}", command.GradeId);
                return Result<AnalysisResultDto?>.Failure($"Failed to edit grade: {ex.Message}");
            }
        }, cancellationToken);
    }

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

    public async Task<Result<CourseGradingDto>> GetGradingResultsByCourseAndGroupAsync(
        Guid courseId, Guid groupId, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving grading results for course ID: {CourseId} and group ID: {GroupId}",
            courseId, groupId);

        try
        {
            var course = await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken);
            if (course == null)
            {
                Logger.LogWarning("Course not found with ID: {CourseId}", courseId);
                throw new Exception("Course not found.");
            }

            var group = await UnitOfWork.StudentsGroups.GetByIdAsync(groupId, cancellationToken);
            if (group == null)
            {
                Logger.LogWarning("Group not found with ID: {GroupId}", groupId);
                throw new Exception("Group not found.");
            }

            var assignments =
                await UnitOfWork.Assignments.GetByGroupIdAndCourseIdAsync(groupId, courseId, cancellationToken);

            var courseGradingDto = course.ToGradingDto(group, courseId, groupId);

            foreach (var assignment in assignments)
            {
                // A shared assignment appears in multiple gradebooks, but this response is group-scoped.
                try
                {
                    var results = await BuildResultsAsync(assignment.Id, group.Students, cancellationToken);
                    courseGradingDto.AssignmentResults.Add(assignment.ToGradingDto(results));
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Failed to retrieve grading results for assignment ID: {AssignmentId}",
                        assignment.Id);
                }
            }

            Logger.LogInformation(
                "Successfully retrieved course grading data for course ID: {CourseId} and group ID: {GroupId}",
                courseId, groupId);

            return Result<CourseGradingDto>.Success(courseGradingDto);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving grading results for course ID: {CourseId} and group ID: {GroupId}",
                courseId, groupId);
            return Result<CourseGradingDto>.Failure(
                $"Failed to retrieve course grading results: {ex.Message}");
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

    public async Task<Result<AnalysisResultDto?>> FinalizeGradeAsync(Guid gradeId,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Finalizing grade with ID: {GradeId}", gradeId);

            try
            {
                var grade = await UnitOfWork.Grades.GetByIdAsync(gradeId, cancellationToken);
                if (grade is null)
                {
                    Logger.LogWarning("Grade not found with ID: {GradeId}", gradeId);
                    throw new Exception("Grade not found.");
                }

                grade.IsFinalized = true;
                UnitOfWork.Grades.Update(grade);
                Logger.LogInformation("Grade finalized with ID: {GradeId}", gradeId);

                var analysisResults = (List<AnalysisResults>?)await UnitOfWork.AnalysisResults
                    .GetByDocumentIdAsync(grade.DocumentId, cancellationToken);
                if (analysisResults is null || analysisResults.Count == 0)
                {
                    Logger.LogWarning("No analysis results found for document ID: {DocumentId}", grade.DocumentId);
                    throw new Exception("Associated analysis result not found.");
                }

                return Result<AnalysisResultDto?>.Success(analysisResults.First().ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error finalizing grade with ID: {GradeId}", gradeId);
                return Result<AnalysisResultDto?>.Failure($"Failed to finalize grade: {ex.Message}");
            }
        }, cancellationToken);
    }
}