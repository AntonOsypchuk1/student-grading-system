using FluentValidation;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SGS.API.Validation;

public sealed class RequestValidationFilter<TRequest>(IValidator<TRequest> validator) : IAsyncActionFilter
    where TRequest : class
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var request in context.ActionArguments.Values.OfType<TRequest>())
        {
            var result = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
            foreach (var error in result.Errors)
            {
                context.ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
            }
        }

        // ApiController owns the HTTP 400 response, including errors from model binding.
        await next();
    }
}
