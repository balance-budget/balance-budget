using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Web.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Accounts;

internal sealed record ListAccountRegisterRequest(
    [FromQuery] int? Skip,
    [FromQuery] int? Take,
    [FromQuery] string? Q,
    [FromQuery] AccountId? PostedAccountId,
    [FromQuery] AccountId? CounterAccountId,
    [FromQuery] DateOnly? From,
    [FromQuery] DateOnly? To,
    [FromQuery] ReconciliationStatus? Status
) : IPagedRequest;

internal sealed class ListAccountRegisterRequestValidator
    : AbstractValidator<ListAccountRegisterRequest>
{
    public ListAccountRegisterRequestValidator()
    {
        Include(new PagedRequestValidator<ListAccountRegisterRequest>());
        RuleFor(x => x.To!.Value)
            .GreaterThanOrEqualTo(x => x.From!.Value)
            .When(x => x.From is not null && x.To is not null);
    }
}
