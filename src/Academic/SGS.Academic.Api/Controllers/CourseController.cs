using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.API.Controllers.Base;
using SGS.API.Extensions;
using SGS.API.Validation;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize]
[ApiController]
[Route("api/courses")]
public class CourseController(ICourseService courseService, TeacherAssignmentAccess access) : BaseApiController
{
    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPost("create")]
    [ValidateRequest<CreateCourseCommand>]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateCourse([FromBody] CreateCourseCommand command, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var teacherUserId)) return Unauthorized();

        var result = await courseService.CreateCourseAsync(command, teacherUserId, cancellationToken);
        return HandleCreatedResult(result, nameof(GetCourseById), new { id = result.Data?.Id });
    }

    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateCourse([FromRoute] Guid id, [FromBody] UpdateCourseDto command,
        CancellationToken cancellationToken)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var teacherUserId))
        {
            return Unauthorized();
        }

        var result = await courseService.UpdateCourseAsync(id, teacherUserId, command, cancellationToken);
        return HandleResult(result);
    }

    // [Authorize(Policy = "RequireAdminRole")]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAllCourses()
    {
        var result = await courseService.GetAllCoursesAsync();
        return HandleCollectionResult(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetCourseById([FromRoute] Guid id)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        var result = await courseService.GetCourseByIdAsync(id);
        return HandleResult(result);
    }
    
    [Authorize(Policy = "RequireTeacherRole")]
    [HttpGet("teacher/{teacherId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetCoursesByTeacher([FromRoute] Guid teacherId)
    {
        if (!this.IsValidGuid(teacherId, out var errorResult))
        {
            return errorResult;
        }

        var result = await courseService.GetCoursesByTeacherAsync(teacherId);
        return HandleCollectionResult(result);
    }

    [HttpGet("student/{studentId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetCoursesByStudent([FromRoute] Guid studentId)
    {
        if (!this.IsValidGuid(studentId, out var errorResult))
        {
            return errorResult;
        }

        var result = await courseService.GetCoursesByStudentAsync(studentId);
        return HandleCollectionResult(result);
    }

    [Authorize(Policy = "RequireAdminRole")]
    [HttpPost("{courseId:guid}/teachers/{teacherId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> AssignTeacherToCourse([FromRoute] Guid courseId, [FromRoute] Guid teacherId)
    {
        if (!this.IsValidGuid(courseId, out var courseErrorResult))
        {
            return courseErrorResult;
        }

        if (!this.IsValidGuid(teacherId, out var teacherErrorResult))
        {
            return teacherErrorResult;
        }

        var result = await courseService.AssignTeacherToCourseAsync(teacherId, courseId);
        return HandleResult(result);
    }

    // [Authorize(Policy = "RequireAdminRole")]
    // [HttpDelete("{courseId:guid}/teachers/{teacherId:guid}")]
    // [ProducesResponseType(StatusCodes.Status200OK)]
    // [ProducesResponseType(StatusCodes.Status400BadRequest)]
    // [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    // [ProducesResponseType(StatusCodes.Status403Forbidden)]
    // [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    // public async Task<IActionResult> RemoveTeacherFromCourse([FromRoute] Guid courseId, [FromRoute] Guid teacherId)
    // {
    //     if (!this.IsValidGuid(courseId, out var courseErrorResult))
    //         return courseErrorResult;
    //
    //     if (!this.IsValidGuid(teacherId, out var teacherErrorResult))
    //         return teacherErrorResult;
    //
    //     var result = await courseService.RemoveTeacherFromCourseAsync(teacherId, courseId);
    //     return HandleResult(result);
    // }

    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPost("{courseId:guid}/groups/{groupId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> AssignGroupToCourse([FromRoute] Guid courseId, [FromRoute] Guid groupId,
        CancellationToken cancellationToken)
    {
        if (!this.IsValidGuid(courseId, out var courseErrorResult))
        {
            return courseErrorResult;
        }

        if (!this.IsValidGuid(groupId, out var groupErrorResult))
        {
            return groupErrorResult;
        }

        if (!TryGetUserId(out var teacherUserId)) return Unauthorized();
        if (!await access.CanManageCourseAsync(teacherUserId, courseId, cancellationToken)) return Forbid();

        var result = await courseService.AssignGroupToCourseAsync(groupId, courseId, cancellationToken);
        return HandleResult(result);
    }

    // [Authorize(Policy = "RequireAdminRole")]
    // [HttpDelete("{courseId:guid}/groups/{groupId:guid}")]
    // [ProducesResponseType(StatusCodes.Status200OK)]
    // [ProducesResponseType(StatusCodes.Status400BadRequest)]
    // [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    // [ProducesResponseType(StatusCodes.Status403Forbidden)]
    // [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    // public async Task<IActionResult> RemoveGroupFromCourse([FromRoute] Guid courseId, [FromRoute] Guid groupId)
    // {
    //     if (!this.IsValidGuid(courseId, out var courseErrorResult))
    //         return courseErrorResult;
    //
    //     if (!this.IsValidGuid(groupId, out var groupErrorResult))
    //         return groupErrorResult;
    //
    //     var result = await courseService.RemoveGroupFromCourseAsync(groupId, courseId);
    //     return HandleResult(result);
    // }
}
