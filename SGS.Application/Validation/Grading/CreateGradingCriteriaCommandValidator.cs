using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Grading;

public sealed class CreateGradingCriteriaCommandValidator : RequestValidator<CreateGradingCriteriaCommand>
{
    public CreateGradingCriteriaCommandValidator()
    {
        RuleFor(command => command.AssignmentId)
            .NotEmpty()
            .WithMessage("Criteria must be associated with an assignment");

        // Preserve the repository's null-or-empty rule; do not introduce a whitespace restriction.
        RuleFor(command => command.Description)
            .Must(description => !string.IsNullOrEmpty(description))
            .WithMessage("Criteria must have a description");
    }
}
