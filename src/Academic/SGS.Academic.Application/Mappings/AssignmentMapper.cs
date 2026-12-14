using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class AssignmentMapper
{
    [MapperIgnoreTarget(nameof(Assignment.Id))]
    [MapperIgnoreTarget(nameof(Assignment.AssignmentGroups))]
    [MapperIgnoreTarget(nameof(Assignment.Course))]
    [MapperIgnoreTarget(nameof(Assignment.Documents))]
    [MapperIgnoreTarget(nameof(Assignment.GradingCriteria))]
    private static partial Assignment MapCreate(CreateAssignmentCommand source);

    public static Assignment ToEntity(this CreateAssignmentCommand source)
    {
        var assignment = MapCreate(source);
        IReadOnlyList<Guid> groupIds = source.GroupIds ?? (source.GroupId.HasValue ? [source.GroupId.Value] : []);
        assignment.AssignmentGroups = groupIds.Select(id => new AssignmentGroup { GroupId = id }).ToList();
        return assignment;
    }

    [MapperIgnoreTarget(nameof(Assignment.Id))]
    [MapperIgnoreTarget(nameof(Assignment.CourseId))]
    [MapperIgnoreTarget(nameof(Assignment.DueDate))]
    [MapperIgnoreTarget(nameof(Assignment.AssignmentGroups))]
    [MapperIgnoreTarget(nameof(Assignment.Course))]
    [MapperIgnoreTarget(nameof(Assignment.Documents))]
    [MapperIgnoreTarget(nameof(Assignment.GradingCriteria))]
    public static partial void ApplyUpdate(this UpdateAssignmentCommand source, Assignment target);

    public static AssignmentDto ToDto(this Assignment source)
    {
        var groupIds = source.AssignmentGroups.Select(g => g.GroupId).OrderBy(id => id).ToArray();
        return new()
        {
            Id = source.Id,
            Title = source.Title,
            Description = source.Description,
            MaxAttempts = source.MaxAttempts,
            DueDate = source.DueDate,
            GroupIds = groupIds,
            GroupId = groupIds.Length == 1 ? groupIds[0] : null,
            CourseId = source.CourseId,
            Course = source.Course?.ToBasicDto()!,
            Group = groupIds.Length == 1 ? source.AssignmentGroups.Single().Group?.ToBasicDto() : null,
            GradingCriteria = source.GradingCriteria.Select(GradingCriteriaMapper.ToDto).ToList()
        };
    }
}
