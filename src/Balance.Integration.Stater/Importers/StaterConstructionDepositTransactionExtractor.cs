using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Integration.Importing;
using Balance.Integration.Pdf;
using Balance.Integration.Stater.Contracts;
using Balance.Integration.Stater.Models;
using Balance.Services.BankTransactions;
using Balance.Services.Contracts;

namespace Balance.Integration.Stater.Importers;

internal sealed class StaterConstructionDepositTransactionExtractor : IBankTransactionExtractor
{
    private const string ImporterKey = "Stater.ConstructionDeposit";
    private const string StatementName = "Stater construction-deposit";
    private static readonly CurrencyCode Eur = new("EUR");

    private readonly IStaterStatementParser _parser;

    public StaterConstructionDepositTransactionExtractor(IStaterStatementParser parser) =>
        _parser = parser;

    public string Key => ImporterKey;

    public string BankName => "Stater";

    public BankAccountType SupportedType => BankAccountType.Savings;

    public Task<Result<IReadOnlyList<BankTransaction>>> ExtractAsync(
        BankAccount bankAccount,
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(bankAccount);
        ArgumentNullException.ThrowIfNull(stream);
        return Task.FromResult(Extract(bankAccount, stream, cancellationToken));
    }

    private Result<IReadOnlyList<BankTransaction>> Extract(
        BankAccount bankAccount,
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        if (StatementGuards.RefuseAccount(bankAccount, Eur, StatementName) is { } refused)
            return refused;

        IReadOnlyList<PdfTextLine> lines;
        try
        {
            lines = PdfTextReader.ExtractLines(stream, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatementGuards.FormatInvalid(StatementName, ex.Message);
        }

        var statement = _parser.Parse(lines);
        if (statement is null)
        {
            return StatementGuards.FormatInvalid(
                StatementName,
                "the file does not match a known layout."
            );
        }

        var ownIdentifiers = StatementValues.OwnIdentifiers(bankAccount);
        if (!ownIdentifiers.Contains(StatementValues.Identifier(statement.AccountNumber)))
        {
            return new InvariantError(
                ErrorCodes.ImportIbanMismatch,
                $"Statement account number '{statement.AccountNumber}' does not match this "
                    + "BankAccount's AccountNumber or Iban."
            );
        }

        if (statement.Rows.Count == 0)
            return Array.Empty<BankTransaction>();

        var bankTransactions = new List<BankTransaction>(statement.Rows.Count);
        foreach (var row in statement.Rows)
            bankTransactions.Add(ToBankTransaction(bankAccount.Id, row));
        return bankTransactions;
    }

    public Task<ImportIdentity?> TryIdentifyAsync(
        ImportFile file,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(file);

        if (!PdfTextReader.LooksLikePdf(file.Content))
            return Task.FromResult<ImportIdentity?>(null);

        IReadOnlyList<PdfTextLine> lines;
        try
        {
            lines = PdfTextReader.ExtractLines(file.Content, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Task.FromResult<ImportIdentity?>(null);
        }
        finally
        {
            if (file.Content.CanSeek)
                file.Content.Seek(0, SeekOrigin.Begin);
        }

        var statement = _parser.Parse(lines);
        var identity = statement is null
            ? null
            : new ImportIdentity(
                ImporterKey,
                SupportedType,
                StatementValues.Identifier(statement.AccountNumber)
            );
        return Task.FromResult(identity);
    }

    private static BankTransaction ToBankTransaction(
        BankAccountId bankAccountId,
        StaterStatementRow row
    ) =>
        new()
        {
            Id = new BankTransactionId(Guid.CreateVersion7()),
            BankAccountId = bankAccountId,
            BookingDate = row.Date,
            Money = new Money(row.AmountMinorUnits, Eur),
            Description = row.Description,
            CounterpartyName = row.CounterpartyName,
            CounterpartyAccountNumber = null,
            RawSource = RowHasher.Normalize(row.RawRecord),
            RowHash = RowHasher.Hash(row.RawRecord),
            ImporterKey = ImporterKey,
        };
}
