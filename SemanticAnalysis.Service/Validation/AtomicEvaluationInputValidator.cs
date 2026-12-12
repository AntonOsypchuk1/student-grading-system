using FluentValidation;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Settings;

namespace SemanticAnalysis.Service.Validation;

public sealed class AtomicEvaluationInputValidator : RequestValidator<AtomicEvaluationValidationInput>
{
    private const string Error = "Invalid atomic evaluation input or size.";

    public AtomicEvaluationInputValidator(IOptions<EvaluationInputSettings> options)
    {
        var settings = options.Value;

        RuleFor(input => input.Question)
            .NotEmpty().WithMessage(Error)
            .MaximumLength(settings.MaxQuestionCharacters).WithMessage(Error);

        RuleFor(input => input.DocumentText)
            .NotEmpty().WithMessage(Error)
            .MaximumLength(settings.MaxDocumentCharacters).WithMessage(Error);

        RuleFor(input => input.Rubric)
            .NotNull().WithMessage(Error)
            .Must(rubric => rubric.Criteria.Count <= settings.MaxCriteria).WithMessage(Error)
            .Must(rubric => rubric.Criteria.Sum(criterion => (long)criterion.Items.Count) <= settings.MaxAtomicItems)
            .WithMessage(Error);
    }
}
