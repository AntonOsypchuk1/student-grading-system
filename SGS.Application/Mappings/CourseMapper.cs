using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class CourseMapper
{
    public static partial CourseBasicDto ToBasicDto(this Course source);

    [MapperIgnoreTarget(nameof(Course.Id))]
    [MapperIgnoreTarget(nameof(Course.Teachers))]
    [MapperIgnoreTarget(nameof(Course.StudentsGroups))]
    [MapperIgnoreTarget(nameof(Course.Assignments))]
    public static partial Course ToEntity(this CreateCourseCommand source);

    public static CourseDto ToDto(this Course source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Description = source.Description,
        Teachers = source.Teachers.Where(teacher => teacher.User is not null)
            .Select(UserMapper.ToCourseTeacherDto).ToList(),
        StudentsGroups = source.StudentsGroups.Select(StudentsGroupMapper.ToBasicDto).ToList()
    };

    // GroupDto currently exposes Course entities; preserve its shallow response shape.
    internal static Course ToGroupCourse(this Course source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Description = source.Description
    };
}
