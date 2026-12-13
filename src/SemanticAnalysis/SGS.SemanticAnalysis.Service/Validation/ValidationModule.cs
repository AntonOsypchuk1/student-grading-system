using FluentValidation;

namespace SemanticAnalysis.Service.Validation;

public static class ValidationModule
{
    public static void AddSemanticValidation(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ValidationModule).Assembly);
        services.AddValidatorsFromAssembly(typeof(AtomicEvaluationInputValidator).Assembly);
    }
}
