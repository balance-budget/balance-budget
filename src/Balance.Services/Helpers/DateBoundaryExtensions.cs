namespace Balance.Services.Helpers;

internal static class DateBoundaryExtensions
{
    public static DateOnly GetMonthStart(this DateOnly date) => new(date.Year, date.Month, 1);

    public static DateOnly GetMonthEnd(this DateOnly date) =>
        new(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));
}
