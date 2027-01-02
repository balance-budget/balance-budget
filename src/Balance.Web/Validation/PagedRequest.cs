using FluentValidation;

namespace Balance.Web.Validation;

/// <summary>The paging and search query parameters every list endpoint shares.</summary>
internal interface IPagedRequest
{
    int? Skip { get; }
    int? Take { get; }
    string? Q { get; }
}

internal static class Paging
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxSearchLength = 200;
}

/// <summary>Included by each list request's validator so the paging rules cannot drift.</summary>
internal sealed class PagedRequestValidator<TRequest> : AbstractValidator<TRequest>
    where TRequest : IPagedRequest
{
    public PagedRequestValidator()
    {
        RuleFor(x => x.Skip).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Take).GreaterThan(0).LessThanOrEqualTo(Paging.MaxPageSize);
        RuleFor(x => x.Q).MaximumLength(Paging.MaxSearchLength);
    }
}
