using System.ComponentModel.DataAnnotations;
using FluentValidation;
using SGS.Application.DTOs;

namespace SGS.Application.Validation.Auth;

public sealed class RegisterUserCommandValidator : RequestValidator<RegisterUserCommand>
{
    public RegisterUserCommandValidator()
    {
        // Preserve the exact DataAnnotations email semantics, including null handling.
        var emailAddress = new EmailAddressAttribute();
        RuleFor(request => request.Email)
            .Must(email => emailAddress.IsValid(email))
            .WithMessage("The Email field is not a valid e-mail address.");
    }
}
