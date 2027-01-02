using Balance.Services.Contracts;
using Balance.Web.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.BankTransactions;

internal sealed record ListBankTransactionsRequest(
    [FromQuery] int? Skip,
    [FromQuery] int? Take,
    [FromQuery] BankTransactionListFilter? Filter,
    [FromQuery] string? Q
) : IPagedRequest;

internal sealed class ListBankTransactionsRequestValidator
    : AbstractValidator<ListBankTransactionsRequest>
{
    public ListBankTransactionsRequestValidator()
    {
        Include(new PagedRequestValidator<ListBankTransactionsRequest>());
        RuleFor(x => x.Filter!.Value).IsInEnum().When(x => x.Filter is not null);
    }
}
