using Balance.Services.Contracts;

namespace Balance.Services.Search;

/// <summary>
/// Static list of routes the SPA exposes as top-level destinations. Mirrors the
/// sidebar's navigation groups and the settings sub-navigation; the launcher
/// matches a trimmed query against each entry's label and keyword aliases so
/// e.g. "tx" finds Bank transactions.
/// </summary>
internal static class PageCatalog
{
    private static readonly IReadOnlyList<PageEntry> Entries =
    [
        new PageEntry("Dashboard", "/", ["home", "overview"]),
        new PageEntry("Activity", "/activity", ["journal", "entries", "ledger"]),
        new PageEntry("Insights", "/reports", ["reports", "spending", "income"]),
        new PageEntry("Outlook", "/outlook", ["forecast", "projection", "recurring"]),
        new PageEntry("Loans", "/loans", ["mortgage", "debt"]),
        new PageEntry("Accounts", "/accounts", ["ledger"]),
        new PageEntry("Counterparties", "/counterparties", ["payees"]),
        new PageEntry(
            "Bank transactions",
            "/bank-transactions",
            ["inbox", "bt", "tx", "transactions"]
        ),
        new PageEntry("Bank imports", "/bank-imports", ["import", "upload", "statement"]),
        new PageEntry("Settings", "/settings", []),
        new PageEntry("Settings · Bank accounts", "/settings/bank-accounts", ["iban", "ledger"]),
        new PageEntry("Settings · Currencies", "/settings/currencies", []),
        new PageEntry("Settings · Users", "/settings/users", ["accounts", "people"]),
        new PageEntry("Settings · API tokens", "/settings/tokens", ["pat"]),
        new PageEntry(
            "Settings · Preferences",
            "/settings/preferences",
            ["language", "theme", "date format", "number format"]
        ),
    ];

    public static IEnumerable<PageHitOutput> Match(string needle)
    {
        // Case-insensitive substring against the label or any keyword. Order is
        // intentional: declaration order matches the sidebar so primary
        // destinations rank above settings sub-pages.
        return Entries
            .Where(e =>
                e.Label.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || e.Keywords.Any(k => k.Contains(needle, StringComparison.OrdinalIgnoreCase))
            )
            .Select(e => new PageHitOutput(e.Label, e.Route));
    }

    private sealed record PageEntry(string Label, string Route, IReadOnlyList<string> Keywords);
}
