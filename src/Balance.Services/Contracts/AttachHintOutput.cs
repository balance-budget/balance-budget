using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// Compact summary of the unique JournalEntry the Attach predicate matched for a BT.
/// </summary>
public sealed record AttachHintOutput(
    JournalEntryId Id,
    DateOnly Date,
    string? Description,
    AccountId OtherAccountId,
    string OtherAccountName
);

/// <summary>
/// One row in the manual JE-picker list (ADR 0013).
/// </summary>
public sealed record AttachCandidateOutput(
    JournalEntryId Id,
    DateOnly Date,
    string? Description,
    AccountId OtherAccountId,
    string OtherAccountName,
    long Amount
);
