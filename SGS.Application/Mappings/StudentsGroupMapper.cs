using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class StudentsGroupMapper
{
    public static partial StudentsGroupBasicDto ToBasicDto(this StudentsGroup source);

    [MapperIgnoreTarget(nameof(StudentsGroup.Id))]
    [MapperIgnoreTarget(nameof(StudentsGroup.Year))]
    [MapperIgnoreTarget(nameof(StudentsGroup.CreatedAt))]
    [MapperIgnoreTarget(nameof(StudentsGroup.UpdatedAt))]
    [MapperIgnoreTarget(nameof(StudentsGroup.Students))]
    [MapperIgnoreTarget(nameof(StudentsGroup.Courses))]
    public static partial StudentsGroup ToEntity(this CreateStudentsGroupDto source);

    [MapperIgnoreTarget(nameof(StudentsGroup.Id))]
    [MapperIgnoreTarget(nameof(StudentsGroup.CreatedAt))]
    [MapperIgnoreTarget(nameof(StudentsGroup.UpdatedAt))]
    [MapperIgnoreTarget(nameof(StudentsGroup.Students))]
    [MapperIgnoreTarget(nameof(StudentsGroup.Courses))]
    public static partial void ApplyUpdate(this GroupDto source, StudentsGroup target);

    public static GroupDto ToDto(this StudentsGroup source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Description = source.Description,
        Year = source.Year,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
        Students = source.Students.Where(student => student.User is not null)
            .Select(UserMapper.ToGroupMemberDto).ToList(),
        Courses = source.Courses.Select(CourseMapper.ToGroupCourse).ToList()
    };
}
