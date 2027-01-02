using Balance.Data.Helpers;

namespace Balance.Tests.Data;

internal sealed class LikePatternTests
{
    [Test]
    [Arguments("rent", "%rent%")]
    [Arguments("50%", @"%50\%%")]
    [Arguments("a_b", @"%a\_b%")]
    [Arguments(@"c:\x", @"%c:\\x%")]
    public async Task Contains_escapes_wildcards_and_the_escape_character(
        string value,
        string expected
    ) => await Assert.That(LikePattern.Contains(value)).IsEqualTo(expected);
}
