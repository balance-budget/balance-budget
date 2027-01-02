using Balance.Services.Contracts;
using Balance.Web.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.BankAccounts;

internal sealed record ListBankAccountsRequest(
    [FromQuery] int? Skip,
    [FromQuery] int? Take,
    [FromQuery] string? Q,
    [FromQuery] BankAccountOwnerFilter? Owner
) : IPagedRequest;

internal sealed class ListBankAccountsRequestValidator : AbstractValidator<ListBankAccountsRequest>
{
    public ListBankAccountsRequestValidator()
    {
        Include(new PagedRequestValidator<ListBankAccountsRequest>());
        RuleFor(x => x.Owner!.Value).IsInEnum().When(x => x.Owner is not null);
    }
}
