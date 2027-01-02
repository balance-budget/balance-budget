using FluentValidation;

namespace Balance.Web.Validation;

internal static class ValidationEndpointFilterExtensions
{
    /// <summary>
    /// Resolves <see cref="IValidator{TRequest}"/> from DI and validates the bound
    /// <typeparamref name="TRequest"/> argument before the handler runs.
    /// </summary>
    public static RouteHandlerBuilder WithValidation<TRequest>(this RouteHandlerBuilder builder)
        where TRequest : notnull
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<ValidationEndpointFilter<TRequest>>();
    }
}
