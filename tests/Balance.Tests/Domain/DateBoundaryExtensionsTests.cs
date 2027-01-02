using Balance.Services.Helpers;

namespace Balance.Tests.Domain;

internal sealed class DateBoundaryExtensionsTests
{
    [Test]
    public async Task GetMonthStart_returns_first_day_of_month()
    {
        await Assert
            .That(new DateOnly(2026, 5, 20).GetMonthStart())
            .IsEqualTo(new DateOnly(2026, 5, 1));
    }

    [Test]
    public async Task GetMonthStart_on_first_of_month_returns_same_day()
    {
        await Assert
            .That(new DateOnly(2026, 5, 1).GetMonthStart())
            .IsEqualTo(new DateOnly(2026, 5, 1));
    }

    [Test]
    public async Task GetMonthEnd_returns_31st_for_31_day_month()
    {
        await Assert
            .That(new DateOnly(2026, 1, 15).GetMonthEnd())
            .IsEqualTo(new DateOnly(2026, 1, 31));
    }

    [Test]
    public async Task GetMonthEnd_returns_30th_for_30_day_month()
    {
        await Assert
            .That(new DateOnly(2026, 4, 1).GetMonthEnd())
            .IsEqualTo(new DateOnly(2026, 4, 30));
    }

    [Test]
    public async Task GetMonthEnd_returns_28th_for_non_leap_february()
    {
        await Assert
            .That(new DateOnly(2025, 2, 10).GetMonthEnd())
            .IsEqualTo(new DateOnly(2025, 2, 28));
    }

    [Test]
    public async Task GetMonthEnd_returns_29th_for_leap_february()
    {
        await Assert
            .That(new DateOnly(2024, 2, 10).GetMonthEnd())
            .IsEqualTo(new DateOnly(2024, 2, 29));
    }

    [Test]
    public async Task SplmComposition_for_mid_month_uses_equivalent_day_last_month()
    {
        var today = new DateOnly(2026, 5, 20);
        var priorPeriodEnd = today.AddMonths(-1);
        var priorPeriodStart = priorPeriodEnd.GetMonthStart();

        await Assert.That(priorPeriodStart).IsEqualTo(new DateOnly(2026, 4, 1));
        await Assert.That(priorPeriodEnd).IsEqualTo(new DateOnly(2026, 4, 20));
    }

    [Test]
    public async Task SplmComposition_for_mar_31_clamps_to_feb_28_in_non_leap_year()
    {
        var today = new DateOnly(2025, 3, 31);
        var priorPeriodEnd = today.AddMonths(-1);
        var priorPeriodStart = priorPeriodEnd.GetMonthStart();

        await Assert.That(priorPeriodStart).IsEqualTo(new DateOnly(2025, 2, 1));
        await Assert.That(priorPeriodEnd).IsEqualTo(new DateOnly(2025, 2, 28));
    }

    [Test]
    public async Task SplmComposition_for_mar_31_clamps_to_feb_29_in_leap_year()
    {
        var today = new DateOnly(2024, 3, 31);
        var priorPeriodEnd = today.AddMonths(-1);
        var priorPeriodStart = priorPeriodEnd.GetMonthStart();

        await Assert.That(priorPeriodStart).IsEqualTo(new DateOnly(2024, 2, 1));
        await Assert.That(priorPeriodEnd).IsEqualTo(new DateOnly(2024, 2, 29));
    }

    [Test]
    public async Task SplmComposition_for_jan_15_crosses_year_boundary()
    {
        var today = new DateOnly(2026, 1, 15);
        var priorPeriodEnd = today.AddMonths(-1);
        var priorPeriodStart = priorPeriodEnd.GetMonthStart();

        await Assert.That(priorPeriodStart).IsEqualTo(new DateOnly(2025, 12, 1));
        await Assert.That(priorPeriodEnd).IsEqualTo(new DateOnly(2025, 12, 15));
    }
}
