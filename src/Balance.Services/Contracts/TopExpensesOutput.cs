using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// This month's top leaf Expense accounts by spend for the dashboard widget (ADR-0030): the top
/// <c>n</c> accounts, an <see cref="OtherAmount"/> bucket for the tail, and the
/// <see cref="TotalAmount"/>. Amounts are positive minor units (magnitude of spend); an account
/// whose refunds outweigh its spend for the month is omitted.
/// </summary>
public sealed record TopExpensesOutput(
    IReadOnlyList<TopExpenseOutput> Slices,
    long OtherAmount,
    long TotalAmount,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    CurrencyCode CurrencyCode
);

public sealed record TopExpenseOutput(AccountId AccountId, string AccountName, long Amount);
