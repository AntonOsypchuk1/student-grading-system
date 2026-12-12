using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class AssignmentMapper
{
    [MapperIgnoreTarget(nameof(Assignment.Id))]
    [MapperIgnoreTarget(nameof(Assignment.Group))]
    [MapperIgnoreTarget(nameof(Assignment.Course))]
    [MapperIgnoreTarget(nameof(Assignment.Documents))]
    [MapperIgnoreTarget(nameof(Assignment.GradingCriteria))]
    public static partial Assignment ToEntity(this CreateAssignmentCommand source);

    [MapperIgnoreTarget(nameof(Assignment.Id))]
    [MapperIgnoreTarget(nameof(Assignment.CourseId))]
    [MapperIgnoreTarget(nameof(Assignment.DueDate))]
    [MapperIgnoreTarget(nameof(Assignment.Group))]
    [MapperIgnoreTarget(nameof(Assignment.Course))]
    [MapperIgnoreTarget(nameof(Assignment.Documents))]
    [MapperIgnoreTarget(nameof(Assignment.GradingCriteria))]
    public static partial void ApplyUpdate(this UpdateAssignmentCommand source, Assignment target);

    public static AssignmentDto ToDto(this Assignment source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Description = source.Description,
        MaxAttempts = source.MaxAttempts,
        DueDate = source.DueDate,
        GroupId = source.GroupId,
        CourseId = source.CourseId,
        Course = source.Course?.ToBasicDto()!,
        Group = source.Group?.ToBasicDto()!,
        GradingCriteria = source.GradingCriteria.Select(GradingCriteriaMapper.ToDto).ToList()
    };
}
