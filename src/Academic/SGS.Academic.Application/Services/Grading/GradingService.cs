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

    private async Task<List<GradingResultDto>> BuildResultsAsync(Guid assignmentId,
        IEnumerable<Student> students, CancellationToken cancellationToken)
    {
        var results = new List<GradingResultDto>();
        foreach (var student in students)
        {
            var document = await UnitOfWork.Documents
                .GetDocumentByUserIdAndAssignmentIdAsync(student.Id, assignmentId, cancellationToken);
            Grade? grade = null;
            if (document is not null)
                grade = (await UnitOfWork.Grades.GetByDocumentIdAsync(document.Id, cancellationToken)).FirstOrDefault();

            results.Add(student.ToGradingResult(assignmentId, document, grade, grade?.Id ?? Guid.NewGuid()));
        }
        return results;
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