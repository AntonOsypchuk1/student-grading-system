using FluentValidation;
using SGS.API.DTOs;
using SGS.Application.Validation;

namespace SGS.API.Validation.Auth;

public sealed class RefreshTokenRequestDtoValidator : RequestValidator<RefreshTokenRequestDto>
{
    public RefreshTokenRequestDtoValidator()
    {
        // Preserve the existing null-or-empty check; whitespace is not a new rejection rule.
        RuleFor(request => request.RefreshToken)
            .Must(token => !string.IsNullOrEmpty(token))
            .WithMessage("Refresh token is required.");
    }
}
