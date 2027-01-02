using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// Compact summary of a JournalEntry the Attach predicate accepts for a BT (an Attach match).
/// </summary>
public sealed record AttachMatchOutput(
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
