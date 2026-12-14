using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.API.Controllers.Base;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize]
[ApiController]
[Route("api/student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentSubmissionController(StudentSubmissionService submissions) : BaseApiController
{
    [HttpGet("submissions")]
    public async Task<IActionResult> List(CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (!await submissions.IsStudentAsync(userId, token)) return Forbid();
        return Ok(await submissions.ListAsync(userId, null, token));
    }

    [HttpGet("assignments/{assignmentId:guid}/submissions")]
    public async Task<IActionResult> ListAssignment(Guid assignmentId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (!await submissions.IsStudentAsync(userId, token)) return Forbid();
        if (!await submissions.CanReadAssignmentAsync(userId, assignmentId, token)) return NotFound();
        return Ok(await submissions.ListAsync(userId, assignmentId, token));
    }

    [HttpGet("submissions/{documentId:guid}/result")]
    public async Task<IActionResult> GetResult(Guid documentId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (!await submissions.IsStudentAsync(userId, token)) return Forbid();
        var result = await submissions.GetAsync(userId, documentId, token);
        return result is null ? NotFound() : Ok(result);
    }
}
