using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// A Suggestion for one Inbox row (ADR-0043): the likeliest counter-side Accounts and the
/// Counterparty, learned from the ledger's own confirmed entries, or the row's own Account when
/// it is a self-transfer.
/// </summary>
/// <param name="Accounts">Up to three candidate Accounts, best first.</param>
/// <param name="CounterpartyId">
/// An existing Counterparty for the row; null when the row is a self-transfer, when history
/// confidently records no Counterparty, or when none is known yet.
/// </param>
/// <param name="NewCounterpartyName">
/// A default name for a new Counterparty, taken from the statement, when no existing Counterparty
/// is known.
/// </param>
/// <param name="Prefill">
/// Both the Account and the Counterparty passed this install's calibrated cutoffs, so the row may
/// arrive filled in for the user to confirm.
/// </param>
/// <param name="Support">How many similar past entries went to the first Account.</param>
/// <param name="IsSelfTransfer">The Counter-side BankAccount is one of your own.</param>
public sealed record SuggestionOutput(
    IReadOnlyList<SuggestedAccountOutput> Accounts,
    CounterpartyId? CounterpartyId,
    string? NewCounterpartyName,
    bool Prefill,
    int Support,
    bool IsSelfTransfer
);

public sealed record SuggestedAccountOutput(AccountId AccountId, double Confidence);
