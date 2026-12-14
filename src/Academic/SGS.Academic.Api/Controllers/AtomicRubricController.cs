using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize(Policy = "RequireTeacherRole")]
[ApiController]
[Route("api/assignments/{assignmentId:guid}/atomic-rubrics")]
public sealed class AtomicRubricController(AtomicRubricVersionService rubrics) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(512 * 1024)]
    public async Task<IActionResult> Publish(Guid assignmentId, [FromBody] AtomicRubricDefinition definition,
        [FromHeader(Name = "Idempotency-Key")] Guid? publicationId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        try
        {
            var version = await rubrics.PublishAsync(teacherId, assignmentId, definition, cancellationToken, publicationId);
            return version is null
                ? NotFound()
                : CreatedAtAction(nameof(GetVersion), new { assignmentId, versionId = version.Id }, version);
        }
        catch (RubricPublicationConflictException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet]
    public async Task<IActionResult> List(Guid assignmentId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var versions = await rubrics.ListAsync(teacherId, assignmentId, cancellationToken);
        return versions is null ? NotFound() : Ok(versions);
    }

    [HttpGet("{versionId:guid}")]
    public async Task<IActionResult> GetVersion(Guid assignmentId, Guid versionId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var version = await rubrics.GetAsync(teacherId, assignmentId, versionId, cancellationToken);
        return version is null ? NotFound() : Ok(version);
    }

    private bool TryGetTeacherId(out Guid teacherId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub),
            out teacherId) && teacherId != Guid.Empty;
}
