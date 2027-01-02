namespace Balance.Services.Helpers;

internal static class TimeProviderExtensions
{
    public static DateOnly GetUtcToday(this TimeProvider timeProvider) =>
        DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
}
