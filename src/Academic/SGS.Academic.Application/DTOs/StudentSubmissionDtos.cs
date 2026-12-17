namespace SGS.Application.DTOs;

// Allow-listed student projection. No storage paths, model scores, evidence or internal diagnostics.
public sealed record StudentSubmissionDto(Guid Id, Guid AssignmentId, string FileName, DateTime UploadedAt,
    string Status, int? PublishedGrade, DateTime? PublishedAtUtc = null);

public sealed record StudentSubmissionResultDto(StudentSubmissionDto Submission, StudentPublishedAssessmentDto? Assessment);

public sealed record StudentPublishedAssessmentDto(string Kind, double ApprovedScore, double MaxScore,
    int PublishedGrade, DateTime? PublishedAtUtc, Guid? RubricVersionId, DateTime? RubricPublishedAtUtc,
    IReadOnlyList<StudentCriterionResultDto> Criteria, string? TeacherComment = null);

public sealed record StudentCriterionResultDto(string Id, string Title, double ApprovedPoints, double MaxPoints,
    IReadOnlyList<StudentRequirementResultDto> Requirements);

public sealed record StudentRequirementResultDto(string Id, string Requirement, double ApprovedPoints, double MaxPoints,
    string? TeacherComment = null);
