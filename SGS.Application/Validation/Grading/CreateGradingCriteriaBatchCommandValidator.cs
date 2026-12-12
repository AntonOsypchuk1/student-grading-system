using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Grading;

public sealed class CreateGradingCriteriaBatchCommandValidator : RequestValidator<CreateGradingCriteriaBatchCommand>
{
    public CreateGradingCriteriaBatchCommandValidator(IValidator<CreateGradingCriteriaCommand> criterionValidator)
    {
        RuleFor(command => command.Criteria)
            .NotEmpty()
            .WithMessage("Criteria list cannot be null or empty");

        // Continue across collection elements even when an earlier element fails.
        RuleForEach(command => command.Criteria)
            .Cascade(CascadeMode.Continue)
            .NotNull()
            .WithMessage("Criteria item cannot be null")
            .SetValidator(criterionValidator);
    }
}
