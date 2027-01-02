using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Dashboard;

internal static class DashboardEndpoints
{
    public const string PathPrefix = "/dashboard";

    // Hardcoded fallback until per-user currency preferences land.
    private static readonly CurrencyCode DefaultCurrency = new("EUR");

    private const TrendRange DefaultTrendRange = TrendRange.ThreeMonths;

    private const NetWorthRange DefaultNetWorthRange = NetWorthRange.OneYear;

    // Top categories shown on the spending widget; the rest fold into an "Other" bucket.
    private const int SpendingCategoryCount = 6;

    public static void MapDashboard(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(PathPrefix).WithTags("Dashboard");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetDashboardSummary");
        group
            .MapGet("/account-balance-trend", GetAccountBalanceTrendAsync)
            .WithName("GetAccountBalanceTrend");
        group.MapGet("/net-worth-trend", GetNetWorthTrendAsync).WithName("GetNetWorthTrend");
        group
            .MapGet("/spending-by-category", GetSpendingByCategoryAsync)
            .WithName("GetDashboardSpendingByCategory");
    }

    private static async Task<Ok<DashboardSummaryOutput>> GetSummaryAsync(
        [FromQuery] CurrencyCode? currency,
        [FromServices] IDashboardService dashboardService,
        CancellationToken cancellationToken
    )
    {
        var output = await dashboardService.GetSummaryAsync(
            currency ?? DefaultCurrency,
            cancellationToken
        );
        return TypedResults.Ok(output);
    }

    private static async Task<Ok<AccountBalanceTrendOutput>> GetAccountBalanceTrendAsync(
        [FromQuery] TrendRange? range,
        [FromQuery] CurrencyCode? currency,
        [FromServices] IDashboardService dashboardService,
        CancellationToken cancellationToken
    )
    {
        var output = await dashboardService.GetAccountBalanceTrendAsync(
            currency ?? DefaultCurrency,
            range ?? DefaultTrendRange,
            cancellationToken
        );
        return TypedResults.Ok(output);
    }

    private static async Task<Ok<NetWorthTrendOutput>> GetNetWorthTrendAsync(
        [FromQuery] NetWorthRange? range,
        [FromQuery] CurrencyCode? currency,
        [FromServices] IDashboardService dashboardService,
        CancellationToken cancellationToken
    )
    {
        var output = await dashboardService.GetNetWorthTrendAsync(
            currency ?? DefaultCurrency,
            range ?? DefaultNetWorthRange,
            cancellationToken
        );
        return TypedResults.Ok(output);
    }

    private static async Task<Ok<SpendingByCategoryOutput>> GetSpendingByCategoryAsync(
        [FromQuery] CurrencyCode? currency,
        [FromServices] IDashboardService dashboardService,
        CancellationToken cancellationToken
    )
    {
        var output = await dashboardService.GetSpendingByCategoryAsync(
            currency ?? DefaultCurrency,
            SpendingCategoryCount,
            cancellationToken
        );
        return TypedResults.Ok(output);
    }
}
