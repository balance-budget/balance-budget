using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Integration.Importing;
using Balance.Integration.Ing.Contracts;
using Balance.Integration.Ing.Helpers;
using Balance.Integration.Ing.Models.BankAccount;
using Balance.Services.BankTransactions;
using Balance.Services.Contracts;
using CsvHelper;

namespace Balance.Integration.Ing.Importers;

internal sealed class IngSavingsAccountTransactionExtractor : IBankTransactionExtractor
{
    private const string ImporterKey = "Ing.SavingsAccount";

    public string Key => ImporterKey;
    public string BankName => "ING";
    public BankAccountType SupportedType => BankAccountType.Savings;

    private static readonly CurrencyCode Eur = new("EUR");

    private readonly IIngSavingsAccountStatementParser _ingSavingsAccountStatementParser;

    public IngSavingsAccountTransactionExtractor(
        IIngSavingsAccountStatementParser ingSavingsAccountStatementParser
    )
    {
        _ingSavingsAccountStatementParser = ingSavingsAccountStatementParser;
    }

    public async Task<Result<IReadOnlyList<BankTransaction>>> ExtractAsync(
        BankAccount bankAccount,
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(bankAccount);
        ArgumentNullException.ThrowIfNull(stream);

        if (StatementGuards.RefuseAccount(bankAccount, Eur, "ING savings-account") is { } refused)
            return refused;

        IReadOnlyList<SavingsAccountStatementRow> rows;
        try
        {
            rows = await _ingSavingsAccountStatementParser.ParseStatementsAsync(
                stream,
                cancellationToken
            );
        }
        catch (Exception ex) when (ex is CsvFormatException or KeyNotFoundException)
        {
            return StatementGuards.FormatInvalid("ING savings-account", ex.Message);
        }

        if (rows.Count == 0)
            return Array.Empty<BankTransaction>();

        var ownIdentifiers = StatementValues.OwnIdentifiers(bankAccount);
        var firstAccount = StatementValues.Identifier(rows[0].Account);

        if (!ownIdentifiers.Contains(firstAccount))
        {
            return new InvariantError(
                ErrorCodes.ImportIbanMismatch,
                $"Statement Account '{rows[0].Account}' does not match this "
                    + "BankAccount's Iban or AccountNumber."
            );
        }

        foreach (var row in rows)
        {
            if (StatementValues.Identifier(row.Account) != firstAccount)
            {
                return new InvariantError(
                    ErrorCodes.ImportAccountColumnDivergence,
                    "Statement file mixes rows from multiple Accounts; all rows must share "
                        + "the same Account value."
                );
            }

            if (!string.IsNullOrWhiteSpace(row.Currency) && !IsEur(row.Currency))
            {
                return new InvariantError(
                    ErrorCodes.ImportCurrencyMismatch,
                    $"ING savings-account statements are in EUR; row dated "
                        + $"{row.Date:yyyy-MM-dd} is in '{row.Currency}'."
                );
            }
        }

        // ING CSVs are most-recent-first. Reverse so insertion order — and the time-ordered
        // BankTransaction.Id we mint per row — matches Date order; a list sorted by
        // (BookingDate, Id) then breaks intra-day ties in CSV-chronological order.
        var bankTransactions = new List<BankTransaction>(rows.Count);
        foreach (var row in rows.Reverse())
        {
            var mapped = ToBankTransaction(bankAccount.Id, row);
            if (mapped.IsFailure)
                return mapped.Error;
            bankTransactions.Add(mapped.Value);
        }
        return bankTransactions;
    }

    public async Task<ImportIdentity?> TryIdentifyAsync(
        ImportFile file,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(file);

        // Fast path: ING embeds the account IBAN in the filename.
        var fromFilename = IngAnchor.FromFilename(file.FileName);
        if (fromFilename is not null)
            return new ImportIdentity(ImporterKey, SupportedType, fromFilename);

        // Slow path: parse the CSV and anchor on the first row's Account. Leave the stream
        // rewound so the eventual import can re-read and re-validate it.
        if (!file.Content.CanSeek)
            return null;

        file.Content.Seek(0, SeekOrigin.Begin);
        IReadOnlyList<SavingsAccountStatementRow> rows;
        try
        {
            rows = await _ingSavingsAccountStatementParser.ParseStatementsAsync(
                file.Content,
                cancellationToken
            );
        }
        catch (Exception ex) when (ex is CsvFormatException or KeyNotFoundException)
        {
            return null;
        }
        finally
        {
            file.Content.Seek(0, SeekOrigin.Begin);
        }

        return rows.Count == 0
            ? null
            : new ImportIdentity(
                ImporterKey,
                SupportedType,
                StatementValues.Identifier(rows[0].Account)
            );
    }

    private static Result<BankTransaction> ToBankTransaction(
        BankAccountId bankAccountId,
        SavingsAccountStatementRow row
    )
    {
        // The savings 'Notifications' column is a plain free-text string (unlike the
        // current-account layout, which carries the structured ING note grammar). It is
        // surfaced as metadata only; the human-facing description comes from the
        // 'Description' column, which is required.
        var description = StatementValues.NullIfBlank(row.Description);
        if (description is null)
        {
            return new InvariantError(
                ErrorCodes.ImportFormatInvalid,
                $"Row dated {row.Date:yyyy-MM-dd} has no usable description "
                    + "('Description' is blank)."
            );
        }

        var signedCents = row.DebitCredit.ToSignedMinorUnits(row.Amount);

        return new BankTransaction
        {
            Id = new BankTransactionId(Guid.CreateVersion7()),
            BankAccountId = bankAccountId,
            BookingDate = row.Date,
            Money = new Money(signedCents, Eur),
            Description = description,
            // Savings rows are own-account transfers; the counterparty is your own current
            // account, resolved from its IBAN in the 'Counterparty' column, not by name.
            CounterpartyName = null,
            CounterpartyAccountNumber = StatementValues.NullIfBlank(row.CounterParty),
            RawSource = RowHasher.Normalize(row.RawRecord),
            RowHash = RowHasher.Hash(row.RawRecord),
            ImporterKey = ImporterKey,
            Metadata = BuildMetadata(row),
        };
    }

    // Anything the extractor parses that is *not* promoted to a BankTransaction column lives
    // here (ADR 0009). The savings layout has no structured note, so only the two free-text
    // columns carry over.
    private static ICollection<BankTransactionMetadataValue> BuildMetadata(
        SavingsAccountStatementRow row
    )
    {
        var metadata = new MetadataBuilder();
        metadata.AddString("Transaction Type", row.TransactionType);
        metadata.AddString("Notes", row.Notifications);
        return metadata.Build();
    }

    private static bool IsEur(string currency) =>
        string.Equals(currency.Trim(), "EUR", StringComparison.OrdinalIgnoreCase);
}
