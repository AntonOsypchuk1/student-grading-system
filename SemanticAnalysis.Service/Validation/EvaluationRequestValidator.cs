using FluentValidation;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Evaluation.Models;
using SGS.Grading;

namespace SemanticAnalysis.Service.Validation;

public sealed class EvaluationRequestValidator : RequestValidator<EvaluationValidationInput>
{
    public EvaluationRequestValidator(IOptions<EvaluationInputSettings> options)
    {
        var settings = options.Value;

        RuleFor(input => input.Request.PageCount)
            .Must((input, count) => count > 0 &&
                HasNativePdf(input.Request) != !string.IsNullOrWhiteSpace(input.Request.DocumentText))
            .WithMessage("Supply exactly one PDF or page-tagged text and a positive page count.")
            .When(input => input.Request.Pipeline == GradingStrategies.PageEvidence);

        RuleFor(input => input.Request.PdfContent)
            .Must((input, pdf) => pdf!.Length <= PageInputContract.MaxPdfBytes &&
                pdf.AsSpan().StartsWith("%PDF-"u8) && !input.Request.PartialExtraction)
            .WithMessage("Invalid native PDF input or extraction status.")
            .When(input => input.Request.Pipeline == GradingStrategies.PageEvidence && HasNativePdf(input.Request));

        RuleFor(input => input.Request.PageCount)
            .Must((input, count) => !HasNativePdf(input.Request) && count == 0)
            .WithMessage("Page input is only supported by the page-evidence strategy.")
            .When(input => input.Request.Pipeline != GradingStrategies.PageEvidence);

        RuleFor(input => input.Request)
            .Must(request =>
                (request.ExpectedModel.Length == 0 && request.ExpectedProvider.Length == 0 && request.ExpectedMaxTokens == 0) ||
                (request.Pipeline == GradingStrategies.PageEvidence && !HasNativePdf(request) &&
                 !string.IsNullOrWhiteSpace(request.ExpectedModel) &&
                 !string.IsNullOrWhiteSpace(request.ExpectedProvider) && request.ExpectedMaxTokens > 0))
            .WithMessage("An explicit model route requires page-text grading and all three route fields.");

        RuleFor(input => input.Request.DocumentText)
            .Must((input, text) => text is not null &&
                (HasNativePdf(input.Request) || !string.IsNullOrWhiteSpace(text)))
            .WithMessage("Document input and question are required.");

        RuleFor(input => input.Request.Question)
            .NotEmpty()
            .WithMessage("Document input and question are required.");

        RuleFor(input => input.Request.DocumentText)
            .MaximumLength(settings.MaxDocumentCharacters)
            .WithMessage("Document or question exceeds the supported text limit.");

        RuleFor(input => input.Request.Question)
            .MaximumLength(settings.MaxQuestionCharacters)
            .WithMessage("Document or question exceeds the supported text limit.");

        RuleFor(input => input.Request.MaxScore)
            .Must(IsPositiveFinite)
            .WithMessage("MaxScore must be finite and positive.");

        RuleFor(input => input.Request.Criteria)
            .Must(criteria => HasValidCriterionCollection(criteria, settings.MaxCriteria))
            .WithMessage($"Provide 1–{settings.MaxCriteria} criteria with unique IDs.");

        // Bound traversal before validating individual criteria. Keep the original item order
        // so the first error returned by the gRPC compatibility adapter is unchanged.
        When(input => HasValidCriterionCollection(input.Request.Criteria, settings.MaxCriteria), () =>
        {
            RuleForEach(input => input.Request.Criteria)
                .Cascade(CascadeMode.Continue)
                .Must(HasValidCriterion)
                .WithMessage("Each criterion needs an ID, description and positive finite scale/weight.")
                .Must((input, criterion) => HasValidConcepts(criterion, input.RequireConcepts))
                .WithMessage("Each criterion needs unique concepts with nonempty lexical alternatives.");

            RuleFor(input => input.Request.Criteria)
                .Must(criteria => double.IsFinite(criteria.Sum(criterion => criterion.Weight)))
                .WithMessage("Total criterion weight is too large.");
        });
    }

    private static bool HasNativePdf(EvaluationRequest request) => request.PdfContent is { Length: > 0 };

    private static bool IsPositiveFinite(double value) => double.IsFinite(value) && value > 0;

    private static bool HasValidCriterionCollection(IReadOnlyList<RubricCriterion>? criteria, int maxCriteria) =>
        criteria is { Count: >= 1 } && criteria.Count <= maxCriteria &&
        criteria.All(criterion => criterion is not null) &&
        criteria.Select(criterion => criterion.Id).Distinct(StringComparer.Ordinal).Count() == criteria.Count;

    private static bool HasValidCriterion(RubricCriterion criterion) =>
        !string.IsNullOrWhiteSpace(criterion.Id) && !string.IsNullOrWhiteSpace(criterion.Description) &&
        IsPositiveFinite(criterion.MaxScore) && IsPositiveFinite(criterion.Weight);

    private static bool HasValidConcepts(RubricCriterion criterion, bool requireConcepts) =>
        criterion.Concepts is { } concepts && concepts.Count <= 100 && (!requireConcepts || concepts.Count > 0) &&
        concepts.All(concept => concept is not null && !string.IsNullOrWhiteSpace(concept.Id) &&
            concept.Alternatives is { Count: >= 1 and <= 20 } &&
            concept.Alternatives.All(alternative => !string.IsNullOrWhiteSpace(alternative))) &&
        concepts.Select(concept => concept.Id).Distinct(StringComparer.Ordinal).Count() == concepts.Count;
}
