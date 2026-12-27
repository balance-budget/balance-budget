using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// The BankAccount a BankTransaction's <c>CounterpartyAccountNumber</c> resolves to (ADR 0042).
/// Exactly one of <see cref="AccountId"/> (one of your own, so a Self-transfer) and
/// <see cref="CounterpartyId"/> is set.
/// </summary>
public sealed record CounterSideBankAccountOutput(
    BankAccountId Id,
    AccountId? AccountId,
    CounterpartyId? CounterpartyId
);
