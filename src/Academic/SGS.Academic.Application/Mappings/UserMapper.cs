using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;
using SGS.Domain.Enums;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target, AutoUserMappings = false)]
public static partial class UserMapper
{
    [MapProperty(nameof(User.Id), nameof(UserDto.UserId))]
    [MapperIgnoreTarget(nameof(UserDto.GroupId))]
    [MapperIgnoreTarget(nameof(UserDto.Group))]
    [MapperIgnoreTarget(nameof(UserDto.Courses))]
    public static partial UserDto ToDto(this User source);

    [MapperIgnoreTarget(nameof(User.Id))]
    [MapperIgnoreTarget(nameof(User.PasswordHash))]
    [MapperIgnoreTarget(nameof(User.Role))]
    public static partial User ToEntity(this RegisterUserCommand source);

    public static UserDto ToDto(this Student source) => new()
    {
        Id = source.Id,
        UserId = source.UserId,
        GroupId = source.GroupId,
        FullName = source.User?.FullName ?? string.Empty,
        Email = source.User?.Email ?? string.Empty,
        Group = source.Group?.ToBasicDto()
    };

    // These projections deliberately do not traverse navigation properties.
    internal static UserDto ToGroupMemberDto(this Student source) => new()
    {
        Id = source.Id,
        UserId = source.UserId,
        FullName = source.User.FullName,
        Email = source.User.Email
    };

    internal static TeacherDto ToCourseTeacherDto(this Teacher source) => new()
    {
        Id = source.Id,
        UserId = source.UserId,
        FullName = source.User.FullName,
        Email = source.User.Email
    };

    // Compatibility with ITokenService, which only reads identity claims.
    public static User ToTokenUser(this UserDto source) => new()
    {
        Id = source.Id,
        FullName = source.FullName,
        Email = source.Email,
        Role = ParseRole(source.Role)
    };

    // Preserve the existing UserDto update contract for this migration.
    // Restrict identity/role updates separately when revising input validation.
    internal static void ApplyExistingUserMapping(this UserDto source, User target)
    {
        target.Id = source.Id;
        target.FullName = source.FullName;
        target.Email = source.Email;
        target.Role = ParseRole(source.Role);
    }

    private static UserRole ParseRole(string? role) =>
        string.IsNullOrEmpty(role) ? default : Enum.Parse<UserRole>(role, ignoreCase: true);
}
