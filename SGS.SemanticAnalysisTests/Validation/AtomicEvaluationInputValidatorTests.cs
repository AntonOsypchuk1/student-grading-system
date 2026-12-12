using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Validation;

namespace SGS.SemanticAnalysisTests.Validation;

public sealed class AtomicEvaluationInputValidatorTests
{
    private readonly AtomicEvaluationInputValidator _validator = new(TestEvaluationSettings.Default);

    [Fact]
    public void Registration_DiscoversAtomicInputValidator()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddSemanticValidation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.IsType<AtomicEvaluationInputValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<AtomicEvaluationValidationInput>>()));
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(10_000, 100_000, true)]
    [InlineData(0, 1, false)]
    [InlineData(1, 0, false)]
    [InlineData(10_001, 1, false)]
    [InlineData(1, 100_001, false)]
    public void Validate_PreservesTextLimits(int questionLength, int documentLength, bool valid)
    {
        var input = new AtomicEvaluationValidationInput(new string('q', questionLength),
            new string('d', documentLength), Rubric(1, 1));

        Assert.Equal(valid, _validator.Validate(input).IsValid);
    }

    [Theory]
    [InlineData(50, 2, true)]
    [InlineData(51, 1, false)]
    [InlineData(1, 100, true)]
    [InlineData(1, 101, false)]
    public void Validate_PreservesCriterionAndTotalItemLimits(int criteria, int itemsPerCriterion, bool valid)
    {
        var input = new AtomicEvaluationValidationInput("Question", "Document", Rubric(criteria, itemsPerCriterion));

        Assert.Equal(valid, _validator.Validate(input).IsValid);
    }

    [Fact]
    public void Validate_CollectsIndependentFailures()
    {
        var input = new AtomicEvaluationValidationInput(" \t", "\n", Rubric(1, 101));
        var result = _validator.Validate(input);

        Assert.Equal(3, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(input.Question));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(input.DocumentText));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(input.Rubric));
        Assert.All(result.Errors, error => Assert.Equal("Invalid atomic evaluation input or size.", error.ErrorMessage));
    }

    [Fact]
    public void Validate_RejectsMissingRubricWithoutDereferencingIt()
    {
        var result = _validator.Validate(new AtomicEvaluationValidationInput("Question", "Document", null!));

        Assert.Equal(nameof(AtomicEvaluationValidationInput.Rubric), Assert.Single(result.Errors).PropertyName);
    }

    private static AtomicRubric Rubric(int criteria, int itemsPerCriterion) => new("assignment", "v1", 100,
        Enumerable.Range(0, criteria).Select(index => new AtomicRubricCriterion($"criterion-{index}", itemsPerCriterion, 1,
            Enumerable.Range(0, itemsPerCriterion).Select(item => new AtomicRubricItem(
                $"item-{index}-{item}", 1, "Requirement", "Evidence rule")).ToArray())).ToArray());
}
