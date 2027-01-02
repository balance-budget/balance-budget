using FluentValidation;

namespace Balance.Web.Endpoints.Admin;

internal sealed record CreateTokenRequest(string Name, DateTime? ExpiresAt);

internal sealed class CreateTokenRequestValidator : AbstractValidator<CreateTokenRequest>
{
    public CreateTokenRequestValidator(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        RuleFor(x => x.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.ExpiresAt)
            .GreaterThan(_ => timeProvider.GetUtcNow().UtcDateTime)
            .When(x => x.ExpiresAt.HasValue)
            .WithMessage("ExpiresAt must be in the future.");
    }
}
