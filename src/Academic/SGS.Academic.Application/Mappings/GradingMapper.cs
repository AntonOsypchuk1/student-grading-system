using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class GradingMapper
{
    public static partial GradeDto ToDto(this Grade source);

    public static AnalysisResultDto ToDto(this AnalysisResults source) =>
        MapAnalysis(source, source.Grade, source.GradeId);

    public static AnalysisResultDto ToDto(this AnalysisResults source, Grade grade) =>
        MapAnalysis(source, grade, grade.Id);

    private static AnalysisResultDto MapAnalysis(AnalysisResults source, Grade? grade, Guid gradeId) => new()
    {
        Id = source.Id,
        DocumentId = source.DocumentId,
        GradeId = gradeId,
        GeneratedSummary = source.GeneratedSummary,
        IsApproved = source.IsApproved,
        CreatedAt = source.CreatedAt,
        Strengths = source.Strengths?.ToList() ?? [],
        AreasForImprovement = source.AreasForImprovement?.ToList() ?? [],
        Grade = grade?.ToDto()
    };

    public static GradingResultDto ToGradingResult(this Student source, Guid assignmentId, Document? document,
        Grade? grade, Guid id) => new()
    {
        Id = id,
        AssignmentId = assignmentId,
        StudentId = source.Id,
        DocumentId = document?.Id ?? Guid.Empty,
        StudentName = source.User.FullName,
        GeneratedGrade = grade?.GeneratedGrade,
        EditedGrade = grade?.EditedGrade,
        IsFinalized = grade?.IsFinalized,
        SubmissionDate = document?.UploadedAt
    };

    public static CourseGradingDto ToGradingDto(this Course source, StudentsGroup group, Guid courseId,
        Guid groupId) => new()
    {
        CourseId = courseId,
        CourseName = source.Title,
        GroupId = groupId,
        GroupName = group.Name
    };

    public static AssignmentResultsDto ToGradingDto(this Assignment source,
        IEnumerable<GradingResultDto> results) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Results = results.ToList()
    };
}
