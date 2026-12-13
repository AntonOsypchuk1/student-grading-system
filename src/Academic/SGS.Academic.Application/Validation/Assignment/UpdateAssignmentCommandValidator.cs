using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Assignment;

public sealed class UpdateAssignmentCommandValidator : RequestValidator<UpdateAssignmentCommand>
{
    public UpdateAssignmentCommandValidator()
    {
        RuleFor(command => command.Title)
            .NotEmpty()
            .WithMessage("The Title field is required.")
            .Length(3, 100)
            .WithMessage("The field Title must be a string with a minimum length of 3 and a maximum length of 100.");

        RuleFor(command => command.Description)
            .NotEmpty()
            .WithMessage("The Description field is required.")
            .Length(10, 1000)
            .WithMessage("The field Description must be a string with a minimum length of 10 and a maximum length of 1000.");

        RuleFor(command => command.MaxAttempts)
            .InclusiveBetween(1, 10)
            .WithMessage("The field MaxAttempts must be between 1 and 10.");
    }
}
