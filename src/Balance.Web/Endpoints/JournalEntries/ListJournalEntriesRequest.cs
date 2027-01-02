using Balance.Data.Entities.Ids;
using Balance.Web.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.JournalEntries;

internal sealed record ListJournalEntriesRequest(
    [FromQuery] int? Skip,
    [FromQuery] int? Take,
    [FromQuery] string? Q,
    [FromQuery] CounterpartyId? CounterpartyId,
    [FromQuery] AccountId? AccountId,
    [FromQuery] DateOnly? From,
    [FromQuery] DateOnly? To
) : IPagedRequest;

internal sealed class ListJournalEntriesRequestValidator
    : AbstractValidator<ListJournalEntriesRequest>
{
    public ListJournalEntriesRequestValidator()
    {
        Include(new PagedRequestValidator<ListJournalEntriesRequest>());
        RuleFor(x => x.To!.Value)
            .GreaterThanOrEqualTo(x => x.From!.Value)
            .When(x => x.From is not null && x.To is not null);
    }
}
