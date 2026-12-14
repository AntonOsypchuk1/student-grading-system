using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SGS.Domain.Common;

namespace SGS.Domain.Entities;

public class Assignment : BaseEntity
{
    [Required]
    public Guid CourseId { get; set; }

    [Required]
    public string Title { get; set; } = null!;

    [Required]
    public string Description { get; set; } = null!;

    [Required]
    public int MaxAttempts { get; set; }

    [Required]
    public DateTime DueDate { get; set; }

    [ForeignKey(nameof(CourseId))]
    public Course Course { get; set; } = null!;

    public ICollection<AssignmentGroup> AssignmentGroups { get; set; } = [];
    public ICollection<Document> Documents { get; set; } = [];
    
    public ICollection<GradingCriteria> GradingCriteria { get; set; } = [];
}