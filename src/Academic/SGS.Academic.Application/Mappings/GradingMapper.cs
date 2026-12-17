using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

public static class GradingMapper
{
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

    public static AssignmentResultsDto ToGradingDto(this Assignment source,
        IEnumerable<GradingResultDto> results) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Results = results.ToList()
    };
}
