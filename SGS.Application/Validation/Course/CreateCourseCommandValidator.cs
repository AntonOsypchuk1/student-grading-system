using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Course;

public sealed class CreateCourseCommandValidator : AbstractValidator<CreateCourseCommand>
{
    public CreateCourseCommandValidator()
    {
        // Preserve the existing StringLength rules. MVC still handles implicit required properties.
        RuleFor(command => command.Title)
            .Length(3, 100)
            .WithMessage("The field Title must be a string with a minimum length of 3 and a maximum length of 100.");

        RuleFor(command => command.Description)
            .Length(10, 500)
            .WithMessage("The field Description must be a string with a minimum length of 10 and a maximum length of 500.");
    }
}
