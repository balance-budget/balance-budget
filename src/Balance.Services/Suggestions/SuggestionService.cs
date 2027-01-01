using Balance.Data;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.Suggestions;

/// <summary>The parts of an Inbox row a Suggestion is computed from.</summary>
internal sealed record SuggestionRow(
    BankTransactionId Id,
    BankAccountId BankAccountId,
    CurrencyCode CurrencyCode,
    string Description,
    string? CounterpartyName,
    CounterSideBankAccountOutput? CounterSide
);

/// <summary>
/// Turns the current <see cref="SuggestionIndex"/> into <see cref="SuggestionOutput"/>s for Inbox
/// rows (ADR-0043), asking for a rebuild first when the index no longer matches the ledger.
/// Only Postable, non-Loan-managed Accounts in the row's Currency are ever suggested.
/// </summary>
internal sealed class SuggestionService
{
    private readonly BalanceDbContext _dbContext;
    private readonly SuggestionIndexHolder _holder;
    private readonly ISuggestionIndexRebuildTrigger _rebuildTrigger;

    public SuggestionService(
        BalanceDbContext dbContext,
        SuggestionIndexHolder holder,
        ISuggestionIndexRebuildTrigger rebuildTrigger
    )
    {
        _dbContext = dbContext;
        _holder = holder;
        _rebuildTrigger = rebuildTrigger;
    }

    public async Task<IReadOnlyDictionary<BankTransactionId, SuggestionOutput>> SuggestAsync(
        IReadOnlyList<SuggestionRow> rows,
        CancellationToken cancellationToken
    )
    {
        var suggestions = new Dictionary<BankTransactionId, SuggestionOutput>();
        if (rows.Count == 0)
            return suggestions;

        var fingerprint = await SuggestionFingerprint.ComputeAsync(_dbContext, cancellationToken);
        if (_holder.Current?.Fingerprint != fingerprint)
            await _rebuildTrigger.RequestAsync(cancellationToken);

        var context = await LoadContextAsync(rows, cancellationToken);
        var index = _holder.Current;
        foreach (var row in rows)
        {
            if (Suggest(row, index, context) is { } suggestion)
                suggestions[row.Id] = suggestion;
        }

        return suggestions;
    }

    private static SuggestionOutput? Suggest(
        SuggestionRow row,
        SuggestionIndex? index,
        SuggestionContext context
    )
    {
        context.BankSideAccounts.TryGetValue(row.BankAccountId, out var bankSide);
        bool IsCandidate(AccountId accountId) =>
            accountId != bankSide
            && context.PostableAccounts.TryGetValue(accountId, out var currency)
            && currency == row.CurrencyCode
            && !context.LoanManagedAccounts.Contains(accountId);

        if (row.CounterSide?.AccountId is { } ownAccount)
        {
            return IsCandidate(ownAccount)
                ? new SuggestionOutput(
                    [new SuggestedAccountOutput(ownAccount, 1)],
                    CounterpartyId: null,
                    NewCounterpartyName: null,
                    Prefill: true,
                    Support: 0,
                    IsSelfTransfer: true
                )
                : null;
        }

        var query = SuggestionQuery.From(
            row.CounterpartyName,
            row.Description,
            row.CounterSide?.Id
        );
        var accountPrediction = index?.PredictAccount(query) ?? NeighborPrediction<AccountId>.Empty;
        var accounts = accountPrediction.Ranked.Where(v => IsCandidate(v.Label)).Take(3).ToList();
        var accountConfident =
            index?.AccountCutoff is { } accountCutoff
            && accountPrediction.HasAnswer
            && IsCandidate(accountPrediction.Ranked[0].Label)
            && accountPrediction.Confidence >= accountCutoff;

        var counterpartyPrediction = index?.PredictCounterparty(query)
            ?? NeighborPrediction<CounterpartyLabel>.Empty;
        var counterpartyConfident =
            index?.CounterpartyCutoff is { } counterpartyCutoff
            && counterpartyPrediction.HasAnswer
            && counterpartyPrediction.Confidence >= counterpartyCutoff
            && (
                counterpartyPrediction.Ranked[0].Label.Id is not { } predicted
                || context.CounterpartyIds.Contains(predicted)
            );

        CounterpartyId? counterpartyId = null;
        string? newCounterpartyName = null;
        if (counterpartyConfident)
        {
            counterpartyId = counterpartyPrediction.Ranked[0].Label.Id;
        }
        else if (SuggestionText.CounterpartyName(row.CounterpartyName) is { } name)
        {
            if (context.CounterpartiesByName.TryGetValue(name, out var existing))
                counterpartyId = existing;
            else
                newCounterpartyName = name;
        }

        if (accounts.Count == 0 && counterpartyId is null && newCounterpartyName is null)
            return null;

        return new SuggestionOutput(
            accounts
                .Select(v => new SuggestedAccountOutput(v.Label, Math.Round(v.Confidence, 4)))
                .ToList(),
            counterpartyId,
            newCounterpartyName,
            Prefill: accountConfident && counterpartyConfident,
            Support: accounts.Count > 0 ? accounts[0].Votes : 0,
            IsSelfTransfer: false
        );
    }

    private async Task<SuggestionContext> LoadContextAsync(
        IReadOnlyList<SuggestionRow> rows,
        CancellationToken cancellationToken
    )
    {
        var bankAccountIds = rows.Select(r => r.BankAccountId).Distinct().ToList();
        var bankSideAccounts = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => bankAccountIds.Contains(b.Id) && b.AccountId != null)
            .ToDictionaryAsync(b => b.Id, b => b.AccountId!.Value, cancellationToken);
        var postableAccounts = await _dbContext
            .Accounts.AsNoTracking()
            .Where(a => a.IsPostable)
            .ToDictionaryAsync(a => a.Id, a => a.CurrencyCode, cancellationToken);
        var loanManagedAccounts = (
            await _dbContext
                .LoanParts.AsNoTracking()
                .Select(p => p.AccountId)
                .Union(_dbContext.Loans.AsNoTracking().Select(l => l.ParentAccountId))
                .ToListAsync(cancellationToken)
        ).ToHashSet();
        var counterparties = await _dbContext
            .Counterparties.AsNoTracking()
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);

        var byName = new Dictionary<string, CounterpartyId>(StringComparer.OrdinalIgnoreCase);
        foreach (var counterparty in counterparties)
        {
            byName.TryAdd(counterparty.Name.Trim(), counterparty.Id);
        }

        return new SuggestionContext(
            bankSideAccounts,
            postableAccounts,
            loanManagedAccounts,
            counterparties.Select(c => c.Id).ToHashSet(),
            byName
        );
    }

    private sealed record SuggestionContext(
        Dictionary<BankAccountId, AccountId> BankSideAccounts,
        Dictionary<AccountId, CurrencyCode> PostableAccounts,
        HashSet<AccountId> LoanManagedAccounts,
        HashSet<CounterpartyId> CounterpartyIds,
        Dictionary<string, CounterpartyId> CounterpartiesByName
    );
}
