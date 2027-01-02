using Balance.Data.Entities;
using Balance.Data.Helpers;

namespace Balance.Integration.Importing;

/// <summary>Conversions every bank's extractor applies to statement values.</summary>
public static class StatementValues
{
    public static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Statement amounts are in major units. Only EUR accounts are imported, and foreign amounts
    /// assume scale 2, which holds for the SEPA-region currencies the banks quote.
    /// </summary>
    public static long ToMinorUnits(decimal amount) => (long)decimal.Round(amount * 100m);

    public static long? ToMinorUnits(decimal? amount) =>
        amount is null ? null : ToMinorUnits(amount.Value);

    /// <summary>A bank-side identifier in canonical form (ADR 0042), empty when blank.</summary>
    public static string Identifier(string? value) =>
        BankAccountIdentifiers.Normalize(value) ?? string.Empty;

    /// <summary>The BankAccount's own IBAN and account number in canonical form.</summary>
    public static IReadOnlySet<string> OwnIdentifiers(BankAccount bankAccount)
    {
        ArgumentNullException.ThrowIfNull(bankAccount);

        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(bankAccount.Iban))
            identifiers.Add(Identifier(bankAccount.Iban));
        if (!string.IsNullOrWhiteSpace(bankAccount.AccountNumber))
            identifiers.Add(Identifier(bankAccount.AccountNumber));
        return identifiers;
    }
}
