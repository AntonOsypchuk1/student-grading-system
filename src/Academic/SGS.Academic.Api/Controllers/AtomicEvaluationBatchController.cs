using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize(Policy = "RequireTeacherRole")]
[ApiController]
[Route("api/atomic-evaluations/batches")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AtomicEvaluationBatchController(AtomicEvaluationJobService jobs) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartAtomicEvaluationBatchCommand command, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var result = await jobs.EnqueueBatchAsync(teacherId, command, cancellationToken);
        return result.Outcome switch
        {
            AtomicEvaluationBatchOutcome.Accepted => AcceptedAtAction(nameof(Get), new { batchId = result.Batch!.Id }, result.Batch),
            AtomicEvaluationBatchOutcome.Existing => Ok(result.Batch),
            AtomicEvaluationBatchOutcome.Invalid => BadRequest(new { error = "Provide a batch ID, assignment, rubric and 1–50 unique document IDs." }),
            AtomicEvaluationBatchOutcome.NotFound => NotFound(),
            AtomicEvaluationBatchOutcome.Disabled => StatusCode(503, new { error = "Atomic evaluation is disabled." }),
            _ => Conflict(new { error = "Batch ID already used with a different request." })
        };
    }

    [HttpGet("{batchId:guid}")]
    public async Task<IActionResult> Get(Guid batchId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var batch = await jobs.GetBatchAsync(teacherId, batchId, cancellationToken);
        return batch is null ? NotFound() : Ok(batch);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid assignmentId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var batches = await jobs.ListBatchesAsync(teacherId, assignmentId, cancellationToken);
        return batches is null ? NotFound() : Ok(batches);
    }

    [HttpPost("{batchId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid batchId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var batch = await jobs.CancelBatchAsync(teacherId, batchId, cancellationToken);
        return batch is null ? NotFound() : Ok(batch);
    }

    private bool TryGetTeacherId(out Guid teacherId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub),
            out teacherId) && teacherId != Guid.Empty;
}
