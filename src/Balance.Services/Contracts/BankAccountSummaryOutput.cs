namespace Balance.Services.Contracts;

public sealed record BankAccountSummaryOutput(
    string? Iban,
    string? AccountNumber,
    string? Bic,
    string? BankName
);
