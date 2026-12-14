namespace SGS.Domain.Entities;

public class AssignmentGroup
{
    public Guid AssignmentId { get; set; }
    public Guid GroupId { get; set; }
    public Assignment Assignment { get; set; } = null!;
    public StudentsGroup Group { get; set; } = null!;
}
