using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Group;

public sealed class CreateStudentsGroupDtoValidator : RequestValidator<CreateStudentsGroupDto>
{
    public CreateStudentsGroupDtoValidator()
    {
        RuleFor(request => request.Name)
            .NotEmpty()
            .WithMessage("The Name field is required.")
            .Length(3, 100)
            .WithMessage("The field Name must be a string with a minimum length of 3 and a maximum length of 100.");

        RuleFor(request => request.Description)
            .MaximumLength(500)
            .WithMessage("The field Description must be a string with a maximum length of 500.");
    }
}
