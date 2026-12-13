using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.Application.Validation;
using SGS.Application.Validation.Grading;

namespace SGS.ServicesTests.Validation;

public sealed class GradingRequestValidatorTests
{
    private readonly CreateGradingCriteriaCommandValidator _criterionValidator = new();

    [Fact]
    public void Validate_SingleCriterionCollectsIndependentFailures()
    {
        var result = _criterionValidator.Validate(new CreateGradingCriteriaCommand());

        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.PropertyName == "AssignmentId");
        Assert.Contains(result.Errors, error => error.PropertyName == "Description");
    }

    [Fact]
    public void Validate_DoesNotIntroduceNewTitleWeightOrScoreRules()
    {
        var command = new CreateGradingCriteriaCommand
        {
            AssignmentId = Guid.NewGuid(), Description = "   ", Title = "", Weight = 0, MaxGrade = 0
        };

        Assert.True(_criterionValidator.Validate(command).IsValid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_BatchRejectsNullOrEmptyCollection(bool useNull)
    {
        var validator = new CreateGradingCriteriaBatchCommandValidator(_criterionValidator);
        var command = new CreateGradingCriteriaBatchCommand { Criteria = useNull ? null! : [] };

        var error = Assert.Single(validator.Validate(command).Errors);
        Assert.Equal("Criteria", error.PropertyName);
    }

    [Fact]
    public void Validate_BatchCollectsFailuresAcrossAllItems()
    {
        var validator = new CreateGradingCriteriaBatchCommandValidator(_criterionValidator);
        var command = new CreateGradingCriteriaBatchCommand
        {
            Criteria = [new(), null!, new() { AssignmentId = Guid.NewGuid() }]
        };

        var result = validator.Validate(command);

        Assert.Equal(4, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.PropertyName == "Criteria[0].AssignmentId");
        Assert.Contains(result.Errors, error => error.PropertyName == "Criteria[0].Description");
        Assert.Contains(result.Errors, error => error.PropertyName == "Criteria[1]");
        Assert.Contains(result.Errors, error => error.PropertyName == "Criteria[2].Description");
    }

    [Fact]
    public void Registration_ResolvesBatchWithItsChildValidator()
    {
        var services = new ServiceCollection();
        services.AddApplicationValidation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var validator = Assert.Single(scope.ServiceProvider.GetServices<IValidator<CreateGradingCriteriaBatchCommand>>());
        var command = new CreateGradingCriteriaBatchCommand
        {
            Criteria = [new() { AssignmentId = Guid.NewGuid(), Description = "First" },
                new() { AssignmentId = Guid.NewGuid(), Description = "Second" }]
        };

        Assert.True(validator.Validate(command).IsValid);
    }
}
