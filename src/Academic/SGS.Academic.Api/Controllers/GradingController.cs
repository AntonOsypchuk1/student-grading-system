using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.API.Controllers.Base;
using SGS.API.Extensions;
using SGS.Application.Interfaces;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize(Policy = "RequireTeacherRole")]
[ApiController]
[Route("api/grading")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GradingController(
    IGradingService gradingService,
    TeacherAssignmentAccess access,
    SubmissionAccess submissionAccess) : BaseApiController
{
    [HttpGet("assignments/{assignmentId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetGradingResultsByAssignment(Guid assignmentId)
    {
        if (!this.IsValidGuid(assignmentId, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await submissionAccess.CanManageAssignmentAsync(actor, assignmentId, HttpContext.RequestAborted)) return NotFound();
        var result = await gradingService.GetGradingResultsByAssignmentAsync(assignmentId);
        return HandleCollectionResult(result);
    }
    
    [HttpGet("course/{courseId:guid}")]
    public async Task<IActionResult> GetCourseGradebook(Guid courseId, [FromQuery] Guid? groupId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var teacherUserId)) return Unauthorized();
        if (!await access.CanManageCourseAsync(teacherUserId, courseId, cancellationToken)) return Forbid();

        var result = await gradingService.GetCourseGradebookAsync(courseId, groupId, cancellationToken);
        return HandleResult(result);
    }

}
