using FluentValidation;

namespace SGS.API.Validation;

public static class ApiValidationModule
{
    public static void AddApiValidation(this IServiceCollection services)
        => services.AddValidatorsFromAssembly(typeof(ApiValidationModule).Assembly);
}
