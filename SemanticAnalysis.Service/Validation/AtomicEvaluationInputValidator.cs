using FluentValidation;

namespace SemanticAnalysis.Service.Validation;

public sealed class AtomicEvaluationInputValidator : RequestValidator<AtomicEvaluationValidationInput>
{
    private const string Error = "Invalid atomic evaluation input or size.";

    public AtomicEvaluationInputValidator()
    {
        RuleFor(input => input.Question)
            .NotEmpty().WithMessage(Error)
            .MaximumLength(10_000).WithMessage(Error);

        RuleFor(input => input.DocumentText)
            .NotEmpty().WithMessage(Error)
            .MaximumLength(100_000).WithMessage(Error);

        RuleFor(input => input.Rubric)
            .NotNull().WithMessage(Error)
            .Must(rubric => rubric.Criteria.Count <= 50).WithMessage(Error)
            .Must(rubric => rubric.Criteria.Sum(criterion => criterion.Items.Count) <= 100).WithMessage(Error);
    }
}
