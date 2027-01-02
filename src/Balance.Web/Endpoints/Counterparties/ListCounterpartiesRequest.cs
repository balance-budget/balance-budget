using Balance.Web.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Counterparties;

internal sealed record ListCounterpartiesRequest(
    [FromQuery] int? Skip,
    [FromQuery] int? Take,
    [FromQuery] string? Q
) : IPagedRequest;

internal sealed class ListCounterpartiesRequestValidator
    : AbstractValidator<ListCounterpartiesRequest>
{
    public ListCounterpartiesRequestValidator()
    {
        Include(new PagedRequestValidator<ListCounterpartiesRequest>());
    }
}
