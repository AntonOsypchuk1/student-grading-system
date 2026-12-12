using FluentValidation;

namespace SGS.Application.Validation;

public abstract class RequestValidator<TRequest> : AbstractValidator<TRequest>
    where TRequest : class
{
    protected RequestValidator()
    {
        ClassLevelCascadeMode = CascadeMode.Continue;
        RuleLevelCascadeMode = CascadeMode.Stop;
    }
}
