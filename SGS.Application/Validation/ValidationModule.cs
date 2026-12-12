using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace SGS.Application.Validation;

public static class ValidationModule
{
    public static void AddApplicationValidation(this IServiceCollection services)
        => services.AddValidatorsFromAssembly(typeof(ValidationModule).Assembly);
}
