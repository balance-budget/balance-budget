namespace Balance.Tests.Api.Helpers;

/// <summary>
/// The fixed "now" of hosts built by <see cref="WebApplicationFactory"/>: mid-month, so
/// month-to-date and prior-month reads never straddle a month boundary, and after every
/// hardcoded ledger date in the suite.
/// </summary>
internal static class TestClock
{
    public static readonly DateTimeOffset Now = new(2027, 1, 13, 12, 0, 0, TimeSpan.Zero);

    public static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
}
