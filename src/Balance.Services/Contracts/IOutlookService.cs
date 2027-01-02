using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// The read-side of the Outlook feature (ADR-0027): the computed-never-stored liquid-balance
/// <c>Projection</c>. Every call recomputes from current ledger balances, the user's
/// <c>JournalEntryTemplate</c>s, and the trailing-actuals <c>Typical spend</c> baseline; an
/// optional <see cref="OutlookScenarioInput"/> overlays an ephemeral what-if.
/// </summary>
public interface IOutlookService
{
    Task<OutlookProjectionOutput> GetProjectionAsync(
        CurrencyCode currencyCode,
        int horizonMonths,
        OutlookScenarioInput? scenario,
        CancellationToken cancellationToken
    );
}

/// <summary>
/// An ephemeral what-if overlay (ADR-0027); never persisted. The three v1 levers: disable existing
/// templates, add hypothetical ones, and override an existing template's expected amount.
/// </summary>
public sealed record OutlookScenarioInput(
    IReadOnlyList<JournalEntryTemplateId> DisabledTemplateIds,
    IReadOnlyList<OutlookScenarioTemplateInput> AddedTemplates,
    IReadOnlyList<OutlookScenarioAmountOverrideInput> AmountOverrides
);

public sealed record OutlookScenarioTemplateInput(
    AccountId AccountId,
    Cadence Cadence,
    DateOnly AnchorDate,
    DateOnly? EndDate,
    long ExpectedAmount
);

public sealed record OutlookScenarioAmountOverrideInput(
    JournalEntryTemplateId TemplateId,
    long ExpectedAmount
);
