using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.API.Controllers.Base;
using SGS.API.Extensions;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize]
[ApiController]
[Route("api/grading")]
public class GradingController(
    IGradingService gradingService,
    IAnalysisService analysisService, LegacyGradingGuard atomicGuard, TeacherAssignmentAccess access) : BaseApiController
{
    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPost("analyze/{docId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> AnalyzeDocument([FromRoute] Guid docId)
    {
        if (!this.IsValidGuid(docId, out var errorResult))
        {
            return errorResult;
        }

        var result = await atomicGuard.RunAnalysisAsync(docId,
            () => analysisService.AnalyzeDocumentAsync(docId), HttpContext.RequestAborted);
        if (result is null)
        {
            return Conflict(new { error = "Use the existing atomic evaluation for this document." });
        }

        return HandleCreatedResult(result, nameof(GetAnalysisResult), new { id = result.Data?.Id });
    }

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

        var result = await gradingService.GetGradingResultsByCourseAndGroupAsync(courseId, groupId);
        return HandleResult(result);
    }
    
    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPut("edit")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EditGrade([FromBody] EditGradeCommand command)
    {
        if (await atomicGuard.IsAtomicGradeAsync(command.GradeId, HttpContext.RequestAborted))
        {
            return Conflict(new { error = "An atomic review grade cannot be edited by the legacy endpoint." });
        }

        var result = await gradingService.EditGradeAsync(command);
        return HandleResult(result);
    }

    [Authorize(Policy = "RequireTeacherRole")]
    [HttpPut("finalize/{gradeId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FinalizeGrade(Guid gradeId)
    {
        if (!this.IsValidGuid(gradeId, out var errorResult))
        {
            return errorResult;
        }

        if (await atomicGuard.IsAtomicGradeAsync(gradeId, HttpContext.RequestAborted))
        {
            return Conflict(new { error = "An atomic review grade is already finalized." });
        }

        var result = await gradingService.FinalizeGradeAsync(gradeId);
        return HandleResult(result);
    }
}