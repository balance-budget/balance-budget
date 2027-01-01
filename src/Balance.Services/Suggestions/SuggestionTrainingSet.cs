using Balance.Data;
using Balance.Data.Entities.Ids;
using Balance.Services.BankTransactions;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.Suggestions;

/// <summary>
/// Loads the confirmed rows the Suggestion engine learns from (ADR-0043): BankTransactions whose
/// entry has exactly one counter-side line, labeled with that line's current Account and the
/// entry's Counterparty. Self-transfers, Loan-managed entries, splits, Dismissed rows and entries
/// shared by several BankTransactions are left out, because their own flows are already exact.
/// </summary>
internal static class SuggestionTrainingSet
{
    public static async Task<IReadOnlyList<SuggestionExample>> LoadAsync(
        BalanceDbContext dbContext,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        var bankSideAccountByBankAccount = await dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => b.AccountId != null)
            .ToDictionaryAsync(b => b.Id, b => b.AccountId!.Value, cancellationToken);
        var ownAccounts = bankSideAccountByBankAccount.Values.ToHashSet();
        var loanManaged = (
            await dbContext
                .LoanParts.AsNoTracking()
                .Select(p => p.AccountId)
                .Union(dbContext.Loans.AsNoTracking().Select(l => l.ParentAccountId))
                .ToListAsync(cancellationToken)
        ).ToHashSet();

        var rows = await dbContext
            .BankTransactions.AsNoTracking()
            .Where(b => b.JournalEntryId != null && b.DismissedAt == null)
            .OrderBy(b => b.BookingDate)
            .ThenBy(b => b.CreatedAt)
            .Select(b => new
            {
                b.BankAccountId,
                JournalEntryId = b.JournalEntryId!.Value,
                b.Description,
                b.CounterpartyName,
                b.CounterpartyAccountNumber,
            })
            .ToListAsync(cancellationToken);
        var referencesPerEntry = rows.GroupBy(r => r.JournalEntryId)
            .ToDictionary(g => g.Key, g => g.Count());

        var entries = await dbContext
            .JournalEntries.AsNoTracking()
            .Select(e => new
            {
                e.Id,
                e.CounterpartyId,
                Lines = e.Lines.Select(l => new { l.AccountId, l.LoanPartId }).ToList(),
            })
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var counterSides = await CounterSideBankAccounts.LoadAsync(
            dbContext,
            rows.Select(r => r.CounterpartyAccountNumber),
            cancellationToken
        );

        var examples = new List<SuggestionExample>(rows.Count);
        foreach (var row in rows)
        {
            if (
                referencesPerEntry[row.JournalEntryId] > 1
                || !entries.TryGetValue(row.JournalEntryId, out var entry)
                || !bankSideAccountByBankAccount.TryGetValue(row.BankAccountId, out var bankSide)
                || entry.Lines.Any(l =>
                    l.LoanPartId is not null || loanManaged.Contains(l.AccountId)
                )
            )
            {
                continue;
            }

            var counterLines = entry.Lines.Where(l => l.AccountId != bankSide).ToList();
            if (counterLines.Count != 1 || ownAccounts.Contains(counterLines[0].AccountId))
                continue;

            var counterSide = counterSides.For(row.CounterpartyAccountNumber);
            if (counterSide?.AccountId is not null)
                continue;

            examples.Add(
                new SuggestionExample(
                    SuggestionQuery.From(row.CounterpartyName, row.Description, counterSide?.Id),
                    counterLines[0].AccountId,
                    entry.CounterpartyId
                )
            );
        }

        return examples;
    }
}
