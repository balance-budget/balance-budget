using Balance.Data.Helpers;

namespace Balance.Integration.Rabobank.Helpers;

// Account-anchor helpers shared by the Rabobank extractors' detection probes (ADR 0034).
// Anchors use the canonical identifier form BankAccounts are stored in.
internal static class RabobankAnchor
{
    public static string Normalize(string? value) =>
        BankAccountIdentifiers.Normalize(value) ?? string.Empty;

    // Rabobank reveals only the last four digits of a card; they are padded to a 16-character mask
    // so the CardIdentifier reads like a masked card number.
    public static string CardIdentifier(string lastFour) =>
        string.Concat(new string('*', 12), lastFour.Trim());

    public static string? FromAccountFilename(string fileName)
    {
        var match = RabobankPatterns.AccountStatementFilename().Match(fileName);
        return match.Success ? Normalize(match.Groups["iban"].Value) : null;
    }

    public static string? FromCreditCardFilename(string fileName)
    {
        var match = RabobankPatterns.CreditCardStatementFilename().Match(fileName);
        return match.Success ? CardIdentifier(match.Groups["last4"].Value) : null;
    }
}
