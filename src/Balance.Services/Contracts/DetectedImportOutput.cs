using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// The result of detecting (and, when confident, importing) a single dropped file.
/// </summary>
public sealed record DetectedImportOutput(
    string FileName,
    ImportFileStatus Status,
    BankAccountId? BankAccountId,
    string? AccountAnchor,
    int Imported,
    int SkippedAsDuplicate,
    string? Detail
);

/// <summary>
/// The outcome of detecting a dropped statement file. Only <see cref="Imported"/> is automatic;
/// the rest surface for manual resolution.
/// </summary>
public enum ImportFileStatus
{
    /// Detected an unambiguous owned account and imported the file.
    Imported,

    /// No registered importer recognized the file.
    Unrecognized,

    /// Recognized, but the account anchor matched no owned BankAccount.
    NoMatchingAccount,

    /// The anchor matched more than one owned BankAccount.
    AmbiguousMatch,

    /// The matched BankAccount has no importer configured.
    NotImportable,

    /// Recognized and matched, but the import itself failed (e.g. content re-validation).
    Failed,
}
