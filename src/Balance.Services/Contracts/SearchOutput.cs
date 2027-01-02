using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record SearchOutput(
    SearchSectionOutput<AccountHitOutput> Accounts,
    SearchSectionOutput<CounterpartyHitOutput> Counterparties,
    SearchSectionOutput<BankAccountHitOutput> BankAccounts,
    SearchSectionOutput<JournalEntryHitOutput> JournalEntries,
    SearchSectionOutput<PageHitOutput> Pages
);

public sealed record SearchSectionOutput<T>(IReadOnlyList<T> Items, int TotalCount);

public sealed record AccountHitOutput(AccountId Id, string Name, AccountType AccountType);

public sealed record CounterpartyHitOutput(CounterpartyId Id, string Name);

public sealed record BankAccountHitOutput(
    BankAccountId Id,
    BankAccountType Type,
    string? Iban,
    string? AccountNumber,
    string? CardIdentifier,
    string? BankName,
    string? AccountHolderName
);

public sealed record JournalEntryHitOutput(JournalEntryId Id, DateOnly Date, string? Description);

public sealed record PageHitOutput(string Label, string Route);
