using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.Application.Validation;
using SGS.Application.Validation.Assignment;
using SGS.Application.Validation.Group;

namespace SGS.ServicesTests.Validation;

public sealed class AcademicRequestValidatorTests
{
    private readonly CreateStudentsGroupDtoValidator _groupValidator = new();
    private readonly UpdateAssignmentCommandValidator _assignmentValidator = new();

    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(3, 0, true)]
    [InlineData(100, 500, true)]
    [InlineData(101, 0, false)]
    [InlineData(3, 501, false)]
    public void GroupValidation_PreservesLengthBoundaries(int nameLength, int descriptionLength, bool expected)
    {
        var request = new CreateStudentsGroupDto
        {
            Name = new string('a', nameLength),
            Description = new string('b', descriptionLength)
        };

        Assert.Equal(expected, _groupValidator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GroupValidation_CollectsRequiredAndLengthFailures(string? name)
    {
        var request = new CreateStudentsGroupDto { Name = name!, Description = new string('x', 501) };
        var result = _groupValidator.Validate(request);

        Assert.Equal(2, result.Errors.Count);
        Assert.Equal("The Name field is required.", Assert.Single(result.Errors,
            error => error.PropertyName == nameof(CreateStudentsGroupDto.Name)).ErrorMessage);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateStudentsGroupDto.Description));
    }

    [Fact]
    public void GroupValidation_AllowsNullDescription()
    {
        Assert.True(_groupValidator.Validate(new CreateStudentsGroupDto { Name = "Group" }).IsValid);
    }

    [Theory]
    [InlineData(2, 10, 1, false)]
    [InlineData(3, 10, 1, true)]
    [InlineData(100, 1000, 10, true)]
    [InlineData(101, 10, 1, false)]
    [InlineData(3, 9, 1, false)]
    [InlineData(3, 1001, 1, false)]
    [InlineData(3, 10, 0, false)]
    [InlineData(3, 10, 11, false)]
    public void AssignmentValidation_PreservesLengthAndAttemptBoundaries(
        int titleLength, int descriptionLength, int maxAttempts, bool expected)
    {
        var command = new UpdateAssignmentCommand
        {
            Title = new string('a', titleLength),
            Description = new string('b', descriptionLength),
            MaxAttempts = maxAttempts,
            GradingCriteria = []
        };

        // Default DueDate and IDs were not rejected by the previous annotations.
        Assert.Equal(expected, _assignmentValidator.Validate(command).IsValid);
    }

    [Fact]
    public void AssignmentValidation_CollectsAllIndependentFailures()
    {
        var command = new UpdateAssignmentCommand
        {
            Title = "   ", Description = "Short", MaxAttempts = 0, GradingCriteria = []
        };
        var result = _assignmentValidator.Validate(command);

        Assert.Equal(3, result.Errors.Count);
        Assert.Equal("The Title field is required.", Assert.Single(result.Errors,
            error => error.PropertyName == nameof(UpdateAssignmentCommand.Title)).ErrorMessage);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateAssignmentCommand.Description));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateAssignmentCommand.MaxAttempts));
    }

    [Fact]
    public void Registration_DiscoversBothValidators()
    {
        var services = new ServiceCollection();
        services.AddApplicationValidation();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<CreateStudentsGroupDtoValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<CreateStudentsGroupDto>>()));
        Assert.IsType<UpdateAssignmentCommandValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<UpdateAssignmentCommand>>()));
    }
}
