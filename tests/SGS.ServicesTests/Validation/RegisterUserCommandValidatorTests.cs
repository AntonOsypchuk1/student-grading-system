using System.ComponentModel.DataAnnotations;
using SGS.Application.DTOs;
using SGS.Application.Validation.Auth;

namespace SGS.ServicesTests.Validation;

public sealed class RegisterUserCommandValidatorTests
{
    private readonly RegisterUserCommandValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("@example.com")]
    [InlineData("user@")]
    [InlineData("user@@example.com")]
    [InlineData("user@example.com\n")]
    [InlineData("user@example.com")]
    [InlineData("user@localhost")]
    public void Validate_PreservesPreviousEmailRule(string? email)
    {
        var result = _validator.Validate(new RegisterUserCommand { Email = email! });
        Assert.Equal(new EmailAddressAttribute().IsValid(email), result.IsValid);
        if (!result.IsValid)
        {
            var error = Assert.Single(result.Errors);
            Assert.Equal(nameof(RegisterUserCommand.Email), error.PropertyName);
            Assert.Equal("The Email field is not a valid e-mail address.", error.ErrorMessage);
        }
    }
}
