using Balance.Data.Entities.Ids;

namespace Balance.Web.Endpoints;

internal static class ReportingDefaults
{
    /// <summary>The currency reporting reads use when the request names none.</summary>
    public static readonly CurrencyCode Currency = new("EUR");
}
