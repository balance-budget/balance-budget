using Balance.Data;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.Suggestions;

/// <summary>
/// A cheap summary of everything the Suggestion engine learns from. Categorize, Attach, Detach,
/// entry edits and Reassign all move a count or a latest update time, as does linking or
/// unlinking a BankAccount, so an unchanged fingerprint means an unchanged training set.
/// </summary>
internal sealed record SuggestionFingerprint(
    int CategorizedCount,
    DateTime? CategorizedUpdatedAt,
    int EntryCount,
    DateTime? EntryUpdatedAt,
    int BankAccountCount,
    DateTime? BankAccountUpdatedAt
)
{
    public static async Task<SuggestionFingerprint> ComputeAsync(
        BalanceDbContext dbContext,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        var categorized = dbContext.BankTransactions.Where(b => b.JournalEntryId != null);
        return new SuggestionFingerprint(
            await categorized.CountAsync(cancellationToken),
            await categorized
                .OrderByDescending(b => b.UpdatedAt)
                .Select(b => (DateTime?)b.UpdatedAt)
                .FirstOrDefaultAsync(cancellationToken),
            await dbContext.JournalEntries.CountAsync(cancellationToken),
            await dbContext
                .JournalEntries.OrderByDescending(e => e.UpdatedAt)
                .Select(e => (DateTime?)e.UpdatedAt)
                .FirstOrDefaultAsync(cancellationToken),
            await dbContext.BankAccounts.CountAsync(cancellationToken),
            await dbContext
                .BankAccounts.OrderByDescending(b => b.UpdatedAt)
                .Select(b => (DateTime?)b.UpdatedAt)
                .FirstOrDefaultAsync(cancellationToken)
        );
    }
}
