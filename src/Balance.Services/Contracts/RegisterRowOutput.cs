using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record RegisterRowOutput(
    JournalEntryId JournalEntryId,
    JournalLineId JournalLineId,
    AccountId AccountId,
    string AccountName,
    DateOnly Date,
    string? EntryDescription,
    CounterpartyId? CounterpartyId,
    string? CounterpartyName,
    string? LineDescription,
    ReconciliationStatus ReconciliationStatus,
    Money Amount,
    IReadOnlyList<RegisterRowCounterLegOutput> Counter
);

public sealed record RegisterRowCounterLegOutput(
    AccountId AccountId,
    string AccountName,
    Money Amount
);
