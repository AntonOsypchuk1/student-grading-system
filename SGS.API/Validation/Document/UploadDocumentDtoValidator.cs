using FluentValidation;
using SGS.API.DTOs;
using SGS.Application.Validation;

namespace SGS.API.Validation.Document;

public sealed class UploadDocumentDtoValidator : RequestValidator<UploadDocumentDto>
{
    private const long MaximumFileSize = 10 * 1024 * 1024;

    public UploadDocumentDtoValidator()
    {
        // Preserve the original first-failure order and messages.
        RuleFor(request => request.File)
            .Must(file => file is not null && file.Length != 0)
            .WithMessage("No file uploaded.")
            .Must(file => file!.Length <= MaximumFileSize)
            .WithMessage("File size exceeds limit of 10MB.")
            .Must(file => string.Equals(Path.GetExtension(file!.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Invalid file type. Allowed types are: .pdf");
    }
}
