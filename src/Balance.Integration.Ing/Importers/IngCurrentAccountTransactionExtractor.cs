using System.Globalization;
using System.Reflection;
using System.Text;
using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Integration.Importing;
using Balance.Integration.Ing.Contracts;
using Balance.Integration.Ing.Helpers;
using Balance.Integration.Ing.Models.BankAccount;
using Balance.Integration.Ing.Models.Notes;
using Balance.Services.BankTransactions;
using Balance.Services.Contracts;
using CsvHelper;

namespace Balance.Integration.Ing.Importers;

internal sealed class IngCurrentAccountTransactionExtractor : IBankTransactionExtractor
{
    private const string ImporterKey = "Ing.CurrentAccount";

    public string Key => ImporterKey;
    public string BankName => "ING";
    public BankAccountType SupportedType => BankAccountType.Current;

    private static readonly CurrencyCode Eur = new("EUR");

    private readonly IIngCurrentAccountStatementParser _ingCurrentAccountStatementParser;
    private readonly IIngNoteParser _ingNoteParser;

    public IngCurrentAccountTransactionExtractor(
        IIngCurrentAccountStatementParser ingCurrentAccountStatementParser,
        IIngNoteParser ingNoteParser
    )
    {
        _ingCurrentAccountStatementParser = ingCurrentAccountStatementParser;
        _ingNoteParser = ingNoteParser;
    }

    public async Task<Result<IReadOnlyList<BankTransaction>>> ExtractAsync(
        BankAccount bankAccount,
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(bankAccount);
        ArgumentNullException.ThrowIfNull(stream);

        if (StatementGuards.RefuseAccount(bankAccount, Eur, "ING current-account") is { } refused)
            return refused;

        IReadOnlyList<CurrentAccountStatementRow> rows;
        try
        {
            rows = await _ingCurrentAccountStatementParser.ParseStatementsAsync(
                stream,
                cancellationToken
            );
        }
        catch (Exception ex) when (ex is CsvFormatException or KeyNotFoundException)
        {
            return StatementGuards.FormatInvalid("ING current-account", ex.Message);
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
        }

        // ING CSVs are most-recent-first. Reverse so insertion order — and the time-ordered
        // BankTransaction.Id we mint per row — matches BookingDate order; a list sorted by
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
        IReadOnlyList<CurrentAccountStatementRow> rows;
        try
        {
            rows = await _ingCurrentAccountStatementParser.ParseStatementsAsync(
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

    private Result<BankTransaction> ToBankTransaction(
        BankAccountId bankAccountId,
        CurrentAccountStatementRow row
    )
    {
        var note = _ingNoteParser.ParseNote(row.Notifications);

        var description = FirstNonBlank(note.Description, row.Description);
        if (description is null)
        {
            return new InvariantError(
                ErrorCodes.ImportFormatInvalid,
                $"Row dated {row.Date:yyyy-MM-dd} has no usable description "
                    + "('Name / Description' is blank and 'Notifications' carries no "
                    + "'Description:' field)."
            );
        }

        var counterpartyName = StatementValues.NullIfBlank(row.Description);
        var counterpartyAccountNumber = ResolveCounterpartyAccountNumber(row, note);
        var signedCents = row.DebitCredit.ToSignedMinorUnits(row.Amount);

        var foreignAmountMinor = StatementValues.ToMinorUnits(note.ForeignCurrencyAmount?.Amount);
        var foreignCurrencyCode = StatementValues.NullIfBlank(
            note.ForeignCurrencyAmount?.CurrencyCode
        );
        var exchangeRate =
            note.ForeignCurrencyRate == 0m ? (decimal?)null : note.ForeignCurrencyRate;

        return new BankTransaction
        {
            Id = new BankTransactionId(Guid.CreateVersion7()),
            BankAccountId = bankAccountId,
            BookingDate = row.Date,
            Money = new Money(signedCents, Eur),
            Description = description,
            CounterpartyName = counterpartyName,
            CounterpartyAccountNumber = counterpartyAccountNumber,
            RawSource = RowHasher.Normalize(row.RawRecord),
            RowHash = RowHasher.Hash(row.RawRecord),
            ValueDate = note.ValueDate,
            Reference = StatementValues.NullIfBlank(note.Reference),
            MandateId = StatementValues.NullIfBlank(note.MandateId),
            SepaCreditorId = StatementValues.NullIfBlank(note.Creditor?.Id),
            ForeignAmount = foreignAmountMinor,
            ForeignCurrencyCode = foreignCurrencyCode,
            ExchangeRate = exchangeRate,
            ImporterKey = ImporterKey,
            Metadata = BuildMetadata(row, note),
        };
    }

    // Anything the extractor parses that is *not* promoted to a BankTransaction column lives
    // here (ADR 0009). Keys are global namespace; bank-prefixed only for genuinely
    // bank-specific extras. Nested values flatten with dotted keys.
    private static ICollection<BankTransactionMetadataValue> BuildMetadata(
        CurrentAccountStatementRow row,
        IngNote note
    )
    {
        var metadata = new MetadataBuilder();

        // ING-specific fields
        metadata.AddString("Transaction Code", row.Code.ToCode());
        metadata.AddString("Transaction Type", row.TransactionType);
        metadata.AddString("Tags", row.Tag);

        // Notes
        metadata.AddString("Transaction", note.Transaction);
        metadata.AddString("Term", note.Term);

        if (
            note.ForeignCurrencyMarkUp is { } markUp
            && StatementValues.ToMinorUnits(note.ForeignCurrencyRate) is { } rate
            && StatementValues.ToMinorUnits(markUp.Amount) is { } markUpAmount
        )
        {
            metadata.AddInteger("Foreign Currency Rate", rate);
            metadata.AddInteger("Foreign Currency Mark Up Amount", markUpAmount);
            metadata.AddString("Foreign Currency Mark Up Code", markUp.CurrencyCode);
        }

        if (
            note.ForeignCurrencyFee is { } fee
            && StatementValues.ToMinorUnits(fee.Amount) is { } feeAmount
        )
        {
            metadata.AddInteger("Foreign Currency Fee Amount", feeAmount);
            metadata.AddString("Foreign Currency Fee Code", fee.CurrencyCode);
        }

        metadata.AddString("SEPA Description", note.Creditor?.Description);
        metadata.AddString("SEPA Other Party", note.OtherParty);

        // A row is either a card payment (carries a CardSequence) or a transfer (carries a
        // DateTime), never both — so exactly one "Date" metadata entry is written. Writing both
        // unconditionally would produce two values under the same key (there is no unique index on
        // (BankTransactionId, KeyId)); the else keeps the key single-valued.
        if (note.CardSequence is { } cardSequence)
        {
            // Card payment: use the card sequence for the exact date / time.
            metadata.AddString("Card Sequence Number", cardSequence.SequenceNumber);
            metadata.AddString(
                "Date",
                cardSequence.DateTime.ToString("o", CultureInfo.InvariantCulture)
            );
        }
        else
        {
            // Transfer: use the date / time field.
            metadata.AddString("Date", note.DateTime?.ToString("o", CultureInfo.InvariantCulture));
        }

        metadata.AddString("Other Notes", note.Other);

        return metadata.Build();
    }

    private static string? ResolveCounterpartyAccountNumber(
        CurrentAccountStatementRow row,
        IngNote note
    )
    {
        if (!string.IsNullOrWhiteSpace(row.CounterParty))
            return row.CounterParty;

        // ING own-savings transfers leave 'Counterparty' blank and embed the savings number
        // (D########) in 'Name / Description' or in the parsed note's free-text leftover.
        var pattern = IngPatterns.SavingsAccount();

        var inDescription = pattern.Match(row.Description);
        if (inDescription.Success)
            return inDescription.Value;

        if (!string.IsNullOrWhiteSpace(note.Other))
        {
            var inNoteOther = pattern.Match(note.Other);
            if (inNoteOther.Success)
                return inNoteOther.Value;
        }

        return null;
    }

    private static string? FirstNonBlank(string? a, string? b)
    {
        if (!string.IsNullOrWhiteSpace(a))
            return a;
        if (!string.IsNullOrWhiteSpace(b))
            return b;
        return null;
    }
}
