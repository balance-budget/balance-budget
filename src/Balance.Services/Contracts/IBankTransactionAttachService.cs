using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// State transitions on the <c>BankTransaction</c>↔<c>JournalEntry</c> link (ADR 0012).
/// Attach validates the 7-condition predicate, sets <c>BankTransaction.JournalEntryId</c>,
/// and flips the matching <c>JournalLine.ReconciliationStatus</c> from <c>Uncleared</c> to
/// <c>Cleared</c> in one transaction. Detach is the inverse.
/// </summary>
public interface IBankTransactionAttachService
{
    Task<Result<JournalEntryDetailOutput>> AttachAsync(
        BankTransactionId id,
        JournalEntryId journalEntryId,
        CancellationToken cancellationToken
    );

    Task<Result<JournalEntryDetailOutput>> DetachAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// The Attach hint: the unique <c>JournalEntry</c> the 7-condition Attach predicate
    /// (ADR 0012) accepts for the given BT, or null if zero or several match.
    /// </summary>
    Task<AttachMatchOutput?> ComputeHintAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// The Attach matches for a page of Inbox rows, nearest date first, keyed by the rows that
    /// have at least one. Lookups shared by the rows run once per page rather than once per row.
    /// </summary>
    Task<
        IReadOnlyDictionary<BankTransactionId, IReadOnlyList<AttachMatchOutput>>
    > ComputeMatchesAsync(
        IReadOnlyCollection<BankTransactionId> ids,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Manual JE-picker fallback (ADR 0013): every <c>JournalEntry</c> that satisfies the
    /// *structural* conditions of the Attach predicate (own-account-only lines, currency
    /// match, an available <c>Uncleared</c> slot on the right <c>Account</c>) but with the
    /// date window as a user-controllable filter. The strict 3-day predicate is reserved
    /// for the auto-hint; this list is what the user widens themselves.
    /// </summary>
    Task<Result<IReadOnlyList<AttachCandidateOutput>>> ListCandidatesAsync(
        BankTransactionId id,
        int dateWindowDays,
        CancellationToken cancellationToken
    );
}
