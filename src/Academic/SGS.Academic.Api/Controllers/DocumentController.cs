using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using SGS.API.Controllers.Base;
using SGS.API.DTOs;
using SGS.API.Extensions;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Services.Grading;

namespace SGS.API.Controllers;

[Authorize]
[ApiController]
[Route("api/documents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class DocumentController(
    IDocumentService documentService,
    IValidator<UploadDocumentDto> uploadValidator,
    SubmissionAccess access) : BaseApiController
{
    [HttpPost("upload")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UploadDocument([FromForm] UploadDocumentDto apiDto)
    {
        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await access.IsStudentAsync(actor, HttpContext.RequestAborted) || actor != apiDto.UserId) return Forbid();
        var validation = await uploadValidator.ValidateAsync(apiDto, HttpContext.RequestAborted);
        if (!validation.IsValid)
        {
            return BadRequest(new { error = validation.Errors[0].ErrorMessage });
        }

        var file = apiDto.File!;
        byte[] fileContent;
        using (var memoryStream = new MemoryStream())
        {
            await file.CopyToAsync(memoryStream);
            fileContent = memoryStream.ToArray();
        }

        var command = new UploadDocumentCommand
        {
            UserId = actor,
            AssignmentId = apiDto.AssignmentId,
            FileName = file.FileName,
            FileContent = fileContent
        };

        var result = await documentService.UploadDocumentAsync(command);
        return HandleCreatedResult(result, nameof(GetDocumentById), new { id = result.Data?.Id });
    }
    
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetDocumentById([FromRoute] Guid id)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await access.CanReadDocumentAsync(actor, id, HttpContext.RequestAborted)) return NotFound();
        var result = await documentService.GetDocumentByIdAsync(id);
        if (result.IsSuccess && result.Data is not null && await access.IsStudentAsync(actor, HttpContext.RequestAborted))
            return Ok(SubmissionAccess.StudentMetadata(result.Data));
        return HandleResult(result);
    }
    
    [HttpGet("user/{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetDocumentsByUserId(Guid userId)
    {
        if (!this.IsValidGuid(userId, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        bool student = await access.IsStudentAsync(actor, HttpContext.RequestAborted);
        if (student && actor != userId) return NotFound();
        if (!student && !User.IsInRole("Teacher")) return Forbid();
        var result = await documentService.GetDocumentsByUserIdAsync(userId);
        if (!result.IsSuccess || result.Data is null) return HandleCollectionResult(result);
        if (student) return Ok(result.Data.Where(d => d.UserId == actor).Select(SubmissionAccess.StudentMetadata));
        return Ok(await access.FilterTeacherDocumentsAsync(actor, result.Data, HttpContext.RequestAborted));
    }
    
    [HttpGet("assignment/{assignmentId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetDocumentsByAssignmentId(Guid assignmentId)
    {
        if (!this.IsValidGuid(assignmentId, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        bool student = await access.IsStudentAsync(actor, HttpContext.RequestAborted);
        if (student ? !await access.CanReadStudentAssignmentAsync(actor, assignmentId, HttpContext.RequestAborted)
            : !await access.CanManageAssignmentAsync(actor, assignmentId, HttpContext.RequestAborted)) return NotFound();
        if (student)
        {
            // Do not load another student's document or grade for this legacy collection.
            var own = await documentService.GetDocumentsByUserIdAsync(actor);
            if (!own.IsSuccess || own.Data is null) return HandleCollectionResult(own);
            return Ok(own.Data.Where(d => d.AssignmentId == assignmentId && d.UserId == actor).Select(SubmissionAccess.StudentMetadata));
        }
        var result = await documentService.GetDocumentsByAssignmentIdAsync(assignmentId);
        return HandleCollectionResult(result);
    }
    
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetDocumentByUserIdAndAssignmentId([FromQuery]Guid userId, [FromQuery]Guid assignmentId)
    {
        if (!this.IsValidGuid(userId, out var errorResult) || !this.IsValidGuid(assignmentId, out errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        bool student = await access.IsStudentAsync(actor, HttpContext.RequestAborted);
        if (student ? actor != userId || !await access.CanReadStudentAssignmentAsync(actor, assignmentId, HttpContext.RequestAborted)
            : !await access.CanManageAssignmentAsync(actor, assignmentId, HttpContext.RequestAborted)) return NotFound();
        var result = await documentService.GetDocumentByUserIdAndAssignmentIdAsync(userId, assignmentId);
        if (student && result.IsSuccess && result.Data is not null)
            return result.Data.UserId == actor ? Ok(SubmissionAccess.StudentMetadata(result.Data)) : NotFound();
        return HandleResult(result);
    }
    
    [HttpGet("{id:guid}/download")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DownloadDocument([FromRoute] Guid id)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await access.CanReadDocumentAsync(actor, id, HttpContext.RequestAborted)) return NotFound();
        var documentResult = await documentService.GetDocumentByIdAsync(id);
        if (!documentResult.IsSuccess || documentResult.Data == null)
        {
            return NotFound(new { error = documentResult.Error });
        }

        var contentResult = await documentService.GetDocumentContentBytesAsync(id);
        if (!contentResult.IsSuccess)
        {
            return StatusCode(500, new { error = contentResult.Error });
        }

        string contentType = GetContentType(documentResult.Data.FileName);
        return File(
            contentResult.Data!,
            contentType,
            documentResult.Data.FileName
        );
    }
    
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteDocument([FromRoute] Guid id)
    {
        if (!this.IsValidGuid(id, out var errorResult))
        {
            return errorResult;
        }

        if (!TryGetUserId(out var actor)) return Unauthorized();
        if (!await access.CanReadDocumentAsync(actor, id, HttpContext.RequestAborted)) return NotFound();
        var result = await documentService.DeleteDocumentAsync(id);
        return HandleResult(result);
    }

    private static string GetContentType(string fileName)
    {
        var provider = new FileExtensionContentTypeProvider();
        if (!provider.TryGetContentType(fileName, out string? contentType))
        {
            contentType = "application/octet-stream"; // Default content type
        }

        return contentType;
    }
}