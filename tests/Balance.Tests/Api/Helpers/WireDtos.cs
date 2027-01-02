namespace Balance.Tests.Api.Helpers;

// Wire shapes of the API, declared independently of the server types so the tests pin the JSON
// contract the SPA consumes.

internal sealed record AccountDto(
    Guid Id,
    string Name,
    string AccountType,
    string CurrencyCode,
    string? Code = null,
    bool IsPostable = true,
    bool IsLiquid = true,
    string Horizon = "ShortTerm",
    Guid? ParentAccountId = null,
    MoneyDto? Balance = null,
    BankAccountSummaryDto? BankAccount = null,
    string? IconName = null
);

internal sealed record BankAccountDto(
    Guid Id,
    string? Iban,
    string? AccountNumber,
    string? Bic,
    string? BankName,
    string? AccountHolderName,
    string? CurrencyCode,
    Guid? AccountId,
    Guid? CounterpartyId
);

internal sealed record BankAccountSummaryDto(
    string? Iban,
    string? AccountNumber,
    string? Bic,
    string? BankName
);

internal sealed record BankTransactionDto(
    Guid Id,
    Guid BankAccountId,
    DateOnly BookingDate,
    MoneyDto Money,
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
    Guid? JournalEntryId,
    DateTime? DismissedAt,
    string? DismissedReason,
    DateTime CreatedAt,
    DateTime UpdatedAt
);

internal sealed record CounterpartyDto(Guid Id, string Name);

internal sealed record CreateAccountRequestDto(string Name, string AccountType, string CurrencyCode)
{
    public string Code { get; init; } = $"AC{Guid.NewGuid():N}"[..16];
    public bool IsPostable { get; init; } = true;
    public bool IsLiquid { get; init; } = true;
    public string Horizon { get; init; } = "ShortTerm";
    public Guid? ParentAccountId { get; init; }
    public string? IconName { get; init; }
}

internal sealed record CreateBankAccountRequestDto(
    string? Iban,
    string? AccountNumber,
    string? Bic,
    string? BankName,
    string? AccountHolderName,
    string? CurrencyCode,
    Guid? AccountId,
    Guid? CounterpartyId,
    string Type = "Current",
    string? CardIdentifier = null,
    string? ImporterKey = null
);

internal sealed record CreateBankTransactionRequestDto(
    Guid BankAccountId,
    DateOnly BookingDate,
    long Amount,
    string CurrencyCode,
    string Description,
    string? CounterpartyName = null,
    string? CounterpartyAccountNumber = null
);

internal sealed record CreateCounterpartyRequestDto(string Name);

internal sealed record CreateCurrencyRequestDto(
    string Code,
    string Name,
    int MinorUnitScale,
    string? Symbol
);

internal sealed record CreateJournalEntryRequestDto(
    DateOnly Date,
    string? Description,
    Guid? CounterpartyId,
    IReadOnlyList<CreateJournalLineRequestDto> Lines
);

internal sealed record CreateJournalLineRequestDto(
    Guid AccountId,
    long Amount,
    string? Description
);

internal sealed record JournalEntryDto(
    Guid Id,
    DateOnly Date,
    string? Description,
    Guid? CounterpartyId,
    IReadOnlyList<JournalLineDto> Lines,
    DateTime CreatedAt,
    DateTime UpdatedAt
);

internal sealed record JournalLineDto(
    Guid Id,
    Guid AccountId,
    long Amount,
    string ReconciliationStatus,
    string? Description
);

internal sealed record MoneyDto(long Amount, string CurrencyCode);

internal sealed record ProblemDetailsDto(
    string? Type,
    string? Title,
    int? Status,
    string? Detail,
    string? Instance,
    string? Code
);

internal sealed record ValidationProblemDetailsDto(
    string? Type,
    string? Title,
    int? Status,
    string? Detail,
    string? Instance,
    IReadOnlyDictionary<string, string[]>? Errors
);

internal sealed record RegisterRowDto(
    Guid JournalEntryId,
    Guid JournalLineId,
    Guid AccountId,
    string AccountName,
    DateOnly Date,
    string? EntryDescription,
    Guid? CounterpartyId,
    string? CounterpartyName,
    string? LineDescription,
    string ReconciliationStatus,
    MoneyDto Amount,
    IReadOnlyList<RegisterRowCounterLegDto> Counter
);

internal sealed record RegisterRowCounterLegDto(
    Guid AccountId,
    string AccountName,
    MoneyDto Amount
);
