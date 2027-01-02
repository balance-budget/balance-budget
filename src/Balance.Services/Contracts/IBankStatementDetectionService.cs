using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// The drop-and-detect import orchestrator (ADR 0034). For each dropped file it asks every
/// <see cref="IBankTransactionExtractor"/> to identify the file, resolves the
/// <see cref="ImportIdentity.AccountAnchor"/> to an owned <c>BankAccount</c>, and — only when the
/// match is unambiguous — imports it through the bank-agnostic
/// <see cref="IBankTransactionImportService"/> (which re-validates the file content). Every other
/// case (no match, ambiguous, not importable, unrecognized, failed) is reported for the user to
/// resolve manually; detection never silently imports or drops a file.
/// </summary>
public interface IBankStatementDetectionService
{
    Task<IReadOnlyList<DetectedImportOutput>> DetectAndImportAsync(
        IReadOnlyList<ImportFile> files,
        CancellationToken cancellationToken
    );
}
