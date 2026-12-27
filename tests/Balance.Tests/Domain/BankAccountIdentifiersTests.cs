using Balance.Data.Helpers;

namespace Balance.Tests.Domain;

internal sealed class BankAccountIdentifiersTests
{
    [Test]
    [Arguments("NL00 bank 0123 4567 89", "NL00BANK0123456789")]
    [Arguments("D 595-90523", "D59590523")]
    [Arguments("123.456.789", "123456789")]
    [Arguments("****.****.****.1234", "************1234")]
    [Arguments("1234 **** **** 5678", "1234********5678")]
    [Arguments("nl00\u00A0bank\t0123", "NL00BANK0123")]
    public async Task Normalize_strips_whitespace_and_separators_and_upper_cases(
        string identifier,
        string expected
    )
    {
        await Assert.That(BankAccountIdentifiers.Normalize(identifier)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments(" - . ")]
    public async Task Normalize_returns_null_when_nothing_is_left(string? identifier)
    {
        await Assert.That(BankAccountIdentifiers.Normalize(identifier)).IsNull();
    }
}
