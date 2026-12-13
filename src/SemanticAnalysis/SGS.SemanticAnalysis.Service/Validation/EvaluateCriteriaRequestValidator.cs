using FluentValidation;
using SemanticAnalysis.Service.Protos;

namespace SemanticAnalysis.Service.Validation;

public sealed class EvaluateCriteriaRequestValidator : RequestValidator<EvaluateCriteriaRequest>
{
    private const string Error = "Document and unique rubric criteria are required.";

    public EvaluateCriteriaRequestValidator()
    {
        RuleFor(request => request.DocumentText).NotEmpty().WithMessage(Error);
        RuleFor(request => request.Criteria)
            .NotEmpty().WithMessage(Error)
            .Must(criteria => criteria.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() == criteria.Count)
            .WithMessage(Error);
        RuleForEach(request => request.Criteria)
            .Cascade(CascadeMode.Continue)
            .Must(criterion => !string.IsNullOrWhiteSpace(criterion.Id) &&
                               !string.IsNullOrWhiteSpace(criterion.Description))
            .WithMessage(Error);
    }
}
