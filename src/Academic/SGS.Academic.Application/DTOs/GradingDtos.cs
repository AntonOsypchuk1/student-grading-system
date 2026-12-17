namespace SGS.Application.DTOs;

public class GradingResultDto
{
    public Guid Id { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid StudentId { get; set; }
    public Guid DocumentId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public int? GeneratedGrade { get; set; }
    public int? EditedGrade { get; set; }
    public bool? IsFinalized { get; set; }
    public DateTime? SubmissionDate { get; set; }
}

public class CourseGradingDto
{
    public Guid CourseId { get; set; }
    public string CourseName { get; set; } = string.Empty;
    public Guid GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public List<CourseGradebookStudentDto> Students { get; set; } = [];
    public List<AssignmentResultsDto> AssignmentResults { get; set; } = [];
}

public record CourseGradebookStudentDto(Guid Id, string FullName);

public class AssignmentResultsDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public List<GradingResultDto> Results { get; set; } = [];
}