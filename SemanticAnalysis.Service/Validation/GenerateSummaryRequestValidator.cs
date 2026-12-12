using FluentValidation;
using SemanticAnalysis.Service.Protos;

namespace SemanticAnalysis.Service.Validation;

public sealed class GenerateSummaryRequestValidator : RequestValidator<GenerateSummaryRequest>
{
    private const string Error = "Summary input needs valid evaluation results and score/scale.";

    public GenerateSummaryRequestValidator()
    {
        RuleFor(request => request.EvaluationResult).NotEmpty().WithMessage(Error);
        RuleFor(request => request.MaxScore)
            .Must(score => double.IsFinite(score) && score > 0).WithMessage(Error);
        RuleFor(request => request.Score)
            .Must((request, score) => double.IsFinite(score) && score >= 0 && score <= request.MaxScore)
            .WithMessage(Error);
    }
}
