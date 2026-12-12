using FluentValidation;

namespace SemanticAnalysis.Service.Validation;

internal static class ValidationExtensions
{
    public static async Task ValidateRequestAsync<TRequest>(this IValidator<TRequest> validator,
        TRequest request, CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);
        if (!result.IsValid)
        {
            // Keep the existing single-message InvalidArgument gRPC contract.
            throw new ArgumentException(result.Errors[0].ErrorMessage);
        }
    }
}
