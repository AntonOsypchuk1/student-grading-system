using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.Models;

namespace SGS.API.Controllers.Base;

public class BaseApiController : ControllerBase
{
    protected bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub),
            out userId) && userId != Guid.Empty;

    protected IActionResult HandleResult<T>(Result<T> result)
    {
        if (!result.IsSuccess)
        {
            return StatusCode(500, new ProblemDetails { Detail = result.Error });
        }

        if (result.Data is null)
        {
            return NotFound(new ProblemDetails { Detail = "Resource not found." });
        }

        return Ok(result.Data);
    }

    protected IActionResult HandleCreatedResult<T>(Result<T> result, string actionName, object routeValues)
    {
        if (!result.IsSuccess)
        {
            return BadRequest(new ProblemDetails { Detail = result.Error });
        }

        return CreatedAtAction(actionName, routeValues, result.Data);
    }

    protected IActionResult HandleCollectionResult<T>(Result<IEnumerable<T>> result)
    {
        if (!result.IsSuccess)
        {
            return StatusCode(500, new ProblemDetails { Detail = result.Error });
        }

        if (result.Data is null)
        {
            return NotFound();
        }

        return Ok(result.Data);
    }
}