using Microsoft.AspNetCore.Mvc;

namespace SGS.API.Validation;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ValidateRequestAttribute<TRequest> : TypeFilterAttribute where TRequest : class
{
    public ValidateRequestAttribute() : base(typeof(RequestValidationFilter<TRequest>))
    {
        // Populate ModelState before ApiController's automatic validation filter (order -2000).
        Order = -2100;
    }
}
