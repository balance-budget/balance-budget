using Balance.Data.Entities;
using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record BankTransactionOutput(
    BankTransactionId Id,
    BankAccountId BankAccountId,
    DateOnly BookingDate,
    Money Money,
    string Description,
    string? CounterpartyName,
    string? CounterpartyAccountNumber,
    DateOnly? ValueDate,
    string? Reference,
    string? MandateId,
    string? SepaCreditorId,
    long? ForeignAmount,
    string? ForeignCurrencyCode,
    decimal? ExchangeRate,
    string? ImporterKey,
    JournalEntryId? JournalEntryId,
    DateTime? DismissedAt,
    string? DismissedReason,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<AttachMatchOutput>? AttachMatches = null,
    LoanPaymentHintOutput? LoanPaymentHint = null,
    CounterSideBankAccountOutput? CounterSideBankAccount = null,
    SuggestionOutput? Suggestion = null
);

/// <summary>
/// Loan payment hint (ADR-0025): the row's counterparty account number belongs to the lender of
/// exactly one Loan, so the row routes to that loan's categorize mode.
/// </summary>
public sealed record LoanPaymentHintOutput(LoanId LoanId, string LoanName);
