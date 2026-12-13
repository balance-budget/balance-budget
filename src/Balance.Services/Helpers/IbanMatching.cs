namespace Balance.Services.Helpers;

/// <summary>
/// IBANs reach us however the bank or the user wrote them — grouped in fours, lowercase, or
/// bare — and nothing normalizes them on the way into storage. Matching therefore compares
/// normalized forms, so <c>NL00 bank 1234</c> on a statement row still finds <c>NL00BANK1234</c>
/// on a BankAccount. This is a matching rule only; stored values keep their original formatting.
/// </summary>
internal static class IbanMatching
{
    public static string? Normalize(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban))
            return null;

        Span<char> buffer = stackalloc char[iban.Length];
        var length = 0;
        foreach (var c in iban)
        {
            if (char.IsWhiteSpace(c))
                continue;
            buffer[length++] = char.ToUpperInvariant(c);
        }
        return new string(buffer[..length]);
    }

    public static bool Matches(string? left, string? right)
    {
        var normalizedLeft = Normalize(left);
        return normalizedLeft is not null && normalizedLeft == Normalize(right);
    }
}
