using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize(Policy = "RequireTeacherRole")]
[ApiController]
[Route("api/atomic-evaluations")]
public sealed class AtomicEvaluationController(AtomicEvaluationJobService jobs, AtomicEvaluationResultService results,
    AtomicGradeReviewService reviews) : ControllerBase
{
    [HttpPost("documents/{documentId:guid}")]
    public async Task<IActionResult> Start(Guid documentId, [FromBody] StartAtomicEvaluationCommand command,
        CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        if (documentId == Guid.Empty || command.RubricVersionId == Guid.Empty)
        {
            return BadRequest(new { error = "Document and published rubric version are required." });
        }

        var result = await jobs.EnqueueAsync(teacherId, documentId, command.RubricVersionId, cancellationToken);
        return AdmissionResponse(result);
    }

    [HttpPost("{jobId:guid}/rerun")]
    public async Task<IActionResult> Rerun(Guid jobId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        return AdmissionResponse(await jobs.RerunAsync(teacherId, jobId, cancellationToken));
    }

    private IActionResult AdmissionResponse(AtomicEvaluationStartResult result) =>
        result.Result switch
        {
            AtomicEvaluationAdmissionResult.Accepted => AcceptedAtAction(nameof(Get), new { jobId = result.Job!.Id }, result.Job),
            AtomicEvaluationAdmissionResult.Existing => Ok(result.Job),
            AtomicEvaluationAdmissionResult.NotFound => NotFound(),
            AtomicEvaluationAdmissionResult.Disabled => StatusCode(503, new { error = "Atomic evaluation is disabled." }),
            AtomicEvaluationAdmissionResult.Full => StatusCode(429, new { error = "The grading queue is full." }),
            _ => Conflict(new { error = "The submission cannot start another evaluation or is not eligible." })
        };

    [HttpGet("{jobId:guid}")]
    public async Task<IActionResult> Get(Guid jobId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var job = await jobs.GetAsync(teacherId, jobId, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet("documents/{documentId:guid}")]
    public async Task<IActionResult> GetByDocument(Guid documentId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var job = await jobs.GetByDocumentAsync(teacherId, documentId, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet("{jobId:guid}/result")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetResult(Guid jobId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var result = await results.GetAsync(teacherId, jobId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("{jobId:guid}/review")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetReview(Guid jobId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var review = await reviews.GetAsync(teacherId, jobId, cancellationToken);
        return review is null ? NotFound() : Ok(review);
    }

    [HttpPost("{jobId:guid}/finalize")]
    public async Task<IActionResult> FinalizeEvaluation(Guid jobId, [FromBody] FinalizeAtomicEvaluationCommand command,
        CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var outcome = await reviews.FinalizeAsync(teacherId, jobId, command, cancellationToken);
        return outcome.Outcome switch
        {
            AtomicReviewOutcome.Published => Ok(outcome.Review),
            AtomicReviewOutcome.NotFound => NotFound(),
            AtomicReviewOutcome.Invalid => BadRequest(new { error = outcome.Error }),
            _ => Conflict(new { error = outcome.Error })
        };
    }

    [HttpPost("{jobId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken cancellationToken)
    {
        if (!TryGetTeacherId(out Guid teacherId))
        {
            return Unauthorized();
        }

        var job = await jobs.CancelAsync(teacherId, jobId, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    private bool TryGetTeacherId(out Guid teacherId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub),
            out teacherId) && teacherId != Guid.Empty;
}
