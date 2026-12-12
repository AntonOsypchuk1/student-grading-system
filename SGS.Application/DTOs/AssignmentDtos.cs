namespace SGS.Application.DTOs;

public class CreateAssignmentCommand
{
    public Guid GroupId { get; set; }
    public Guid CourseId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int MaxAttempts { get; set; }
    public DateTime DueDate { get; set; }
    public ICollection<CreateGradingCriteriaCommand>? GradingCriteria { get; set; }
}

public class UpdateAssignmentCommand
{
    public Guid Id { get; set; }
    
    public Guid GroupId { get; set; }
    
    public required string Title { get; set; }
    public required string Description { get; set; }
    public int MaxAttempts { get; set; }
    public DateTime DueDate { get; set; }
    
    public List<UpdateGradingCriteriaCommand> GradingCriteria { get; set; }
}


public class AssignmentDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int MaxAttempts { get; set; }
    public DateTime DueDate { get; set; }
    public Guid GroupId { get; set; }
    public Guid CourseId { get; set; }
    
    public CourseBasicDto Course { get; set; } = null!;
    public StudentsGroupBasicDto Group { get; set; } = null!;
    public ICollection<GradingCriteriaDto> GradingCriteria { get; set; } = [];

}