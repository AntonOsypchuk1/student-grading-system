using SGS.Application.DTOs;
using SGS.Application.Validation.Course;

namespace SGS.ServicesTests.Validation;

public sealed class CreateCourseCommandValidatorTests
{
    private readonly CreateCourseCommandValidator _validator = new();

    [Theory]
    [InlineData(0, 10, false)]
    [InlineData(2, 10, false)]
    [InlineData(3, 10, true)]
    [InlineData(100, 500, true)]
    [InlineData(101, 10, false)]
    [InlineData(3, 9, false)]
    [InlineData(3, 501, false)]
    public void Validate_PreservesExistingLengthBoundaries(int titleLength, int descriptionLength, bool expected)
    {
        var command = new CreateCourseCommand
        {
            Title = new string('a', titleLength),
            Description = new string('b', descriptionLength)
        };

        Assert.Equal(expected, _validator.Validate(command).IsValid);
    }

    [Fact]
    public void Validate_ReportsBothLengthFailures()
    {
        var result = _validator.Validate(new CreateCourseCommand { Title = "a", Description = "b" });

        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateCourseCommand.Title));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateCourseCommand.Description));
    }

    [Fact]
    public void Validate_DoesNotIntroduceWhitespaceOrRequiredRules()
    {
        // The previous explicit StringLength attributes allow these values.
        // MVC separately rejects null for nonnullable request properties.
        Assert.True(_validator.Validate(new CreateCourseCommand { Title = "   ", Description = new string(' ', 10) }).IsValid);
        Assert.True(_validator.Validate(new CreateCourseCommand { Title = null!, Description = null! }).IsValid);
    }
}
