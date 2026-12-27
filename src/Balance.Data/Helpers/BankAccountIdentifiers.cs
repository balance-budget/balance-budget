namespace Balance.Data.Helpers;

/// <summary>
/// The canonical form of a bank-side identifier (IBAN, account number, card identifier, or a
/// statement row's counterparty account number). Banks and users write them grouped, in either
/// case, and with separators (<c>NL00 bank 1234</c>, <c>D 595-90523</c>, <c>123.456.789</c>);
/// the canonical form drops spaces, tabs, line breaks, non-breaking spaces, dashes, and dots and
/// upper-cases the rest. Identifiers are stored in this form, so matching is plain equality.
/// The data migration that normalized existing rows applies the same character set in SQL.
/// </summary>
public static class BankAccountIdentifiers
{
    private static readonly char[] Separators = [' ', '\t', '\r', '\n', '\u00A0', '-', '.'];

    public static string? Normalize(string? identifier)
    {
        if (identifier is null)
            return null;

        var normalized = new string([
            .. identifier.Where(c => !Separators.Contains(c)).Select(char.ToUpperInvariant),
        ]);
        return normalized.Length == 0 ? null : normalized;
    }
}
