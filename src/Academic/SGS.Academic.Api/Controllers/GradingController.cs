using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.API.Controllers.Base;
using SGS.API.Extensions;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize(Policy = "RequireTeacherRole")]
[ApiController]
[Route("api/grading")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GradingController(
    IGradingService gradingService,
    IAnalysisService analysisService, TeacherAssignmentAccess access,
    SubmissionAccess submissionAccess) : BaseApiController
{
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAnalysisResult([FromRoute] Guid id)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await submissionAccess.CanManageAnalysisAsync(actor, id, HttpContext.RequestAborted)) return NotFound();
        var result = await analysisService.GetAnalysisResultByIdAsync(id);
        return HandleResult(result);
    }

    [HttpGet("by-document/{docId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAnalysisResultByDocumentId([FromRoute] Guid docId)
    {
        if (!this.IsValidGuid(docId, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await submissionAccess.CanManageDocumentAsync(actor, docId, HttpContext.RequestAborted)) return NotFound();
        var result = await analysisService.GetAnalysisResultByDocumentIdAsync(docId);
        return HandleResult(result);
    }
    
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
    
    [Authorize(Policy = "RequireTeacherRole")]
    [HttpGet("course/{courseId:guid}")]
    public async Task<IActionResult> GetCourseGradebook(Guid courseId, [FromQuery] Guid? groupId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var teacherUserId)) return Unauthorized();
        if (!await access.CanManageCourseAsync(teacherUserId, courseId, cancellationToken)) return Forbid();

        var result = await gradingService.GetCourseGradebookAsync(courseId, groupId, cancellationToken);
        return HandleResult(result);
    }

    [HttpGet("course/{courseId:guid}&groupId={groupId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetGradingResultsByCourseAndGroup(Guid courseId, Guid groupId)
    {
        if (!this.IsValidGuid(courseId, out var errorResult) || !this.IsValidGuid(groupId, out errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await access.CanManageCourseAsync(actor, courseId, HttpContext.RequestAborted)) return Forbid();
        // Use the scoped gradebook implementation, not the obsolete group read path.
        var result = await gradingService.GetCourseGradebookAsync(courseId, groupId, HttpContext.RequestAborted);
        return HandleResult(result);
    }
}
