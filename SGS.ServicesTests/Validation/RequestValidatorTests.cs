using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.Application.Validation;
using SGS.Application.Validation.Course;

namespace SGS.ServicesTests.Validation;

public sealed class RequestValidatorTests
{
    [Fact]
    public void Registration_DiscoversCourseValidatorByRequestType()
    {
        var services = new ServiceCollection();
        services.AddApplicationValidation();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var validators = scope.ServiceProvider.GetServices<IValidator<CreateCourseCommand>>();

        Assert.IsType<CreateCourseCommandValidator>(Assert.Single(validators));
    }

    [Fact]
    public void Validate_ContinuesAcrossRulesButStopsWithinFailedRuleChain()
    {
        var validator = new ProbeValidator();

        var result = validator.Validate(new ProbeRequest(string.Empty, string.Empty));

        Assert.Equal(2, result.Errors.Count);
        Assert.Equal("NotEmptyValidator", Assert.Single(result.Errors,
            error => error.PropertyName == nameof(ProbeRequest.Title)).ErrorCode);
        Assert.Equal("NotEmptyValidator", Assert.Single(result.Errors,
            error => error.PropertyName == nameof(ProbeRequest.Description)).ErrorCode);
    }

    private sealed record ProbeRequest(string Title, string Description);

    private sealed class ProbeValidator : RequestValidator<ProbeRequest>
    {
        public ProbeValidator()
        {
            RuleFor(request => request.Title).NotEmpty().MinimumLength(3);
            RuleFor(request => request.Description).NotEmpty().MinimumLength(10);
        }
    }
}
