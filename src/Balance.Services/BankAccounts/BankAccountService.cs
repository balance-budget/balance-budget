using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Services.Contracts;
using Balance.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.BankAccounts;

internal sealed class BankAccountService : IBankAccountService
{
    private readonly BalanceDbContext _dbContext;
    private readonly ICurrencyService _currencyService;
    private readonly Dictionary<string, IBankTransactionExtractor> _extractorsByKey;
    private readonly TimeProvider _timeProvider;

    public BankAccountService(
        BalanceDbContext dbContext,
        ICurrencyService currencyService,
        IEnumerable<IBankTransactionExtractor> extractors,
        TimeProvider timeProvider
    )
    {
        _dbContext = dbContext;
        _currencyService = currencyService;
        _extractorsByKey = extractors.ToDictionary(e => e.Key, StringComparer.Ordinal);
        _timeProvider = timeProvider;
    }

    public async Task<PagedOutput<BankAccountOutput>> ListAsync(
        int skip,
        int? take,
        string? search,
        BankAccountOwnerFilter? owner,
        CancellationToken cancellationToken
    )
    {
        IQueryable<BankAccount> filtered = _dbContext.BankAccounts;

        filtered = owner switch
        {
            BankAccountOwnerFilter.Mine => filtered.Where(b => b.AccountId != null),
            BankAccountOwnerFilter.Others => filtered.Where(b => b.CounterpartyId != null),
            _ => filtered,
        };

        var needle = search?.Trim();
        if (!string.IsNullOrEmpty(needle))
        {
            var pattern = $"%{needle}%";
            // Match the bank account's own identifying fields, plus the name of the
            // linked owner — resolved via EXISTS subqueries since BankAccount carries
            // only the foreign keys, not navigation properties.
            filtered = filtered.Where(b =>
                (b.Iban != null && DbFunction.CaseInsensitiveLike(b.Iban, pattern))
                || (
                    b.AccountNumber != null
                    && DbFunction.CaseInsensitiveLike(b.AccountNumber, pattern)
                )
                || (
                    b.CardIdentifier != null
                    && DbFunction.CaseInsensitiveLike(b.CardIdentifier, pattern)
                )
                || (b.BankName != null && DbFunction.CaseInsensitiveLike(b.BankName, pattern))
                || (
                    b.AccountHolderName != null
                    && DbFunction.CaseInsensitiveLike(b.AccountHolderName, pattern)
                )
                || _dbContext.Accounts.Any(a =>
                    a.Id == b.AccountId && DbFunction.CaseInsensitiveLike(a.Name, pattern)
                )
                || _dbContext.Counterparties.Any(c =>
                    c.Id == b.CounterpartyId && DbFunction.CaseInsensitiveLike(c.Name, pattern)
                )
            );
        }

        var totalCount = await filtered.CountAsync(cancellationToken);
        var page = filtered.OrderBy(b => b.CreatedAt).Skip(skip);
        // A null Take means "return everything" — the dropdown and linked-account callers
        // rely on the full, unpaginated list; the list screen passes an explicit page size.
        if (take is { } pageSize)
            page = page.Take(pageSize);
        var items = await page.Select(b => new BankAccountOutput(
                b.Id,
                b.Type,
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
                b.FundingBankAccountId,
                b.Bic,
                b.BankName,
                b.AccountHolderName,
                b.CurrencyCode,
                b.ImporterKey,
                b.AccountId,
                b.CounterpartyId,
                b.CreatedAt,
                b.UpdatedAt
            ))
            .ToListAsync(cancellationToken);
        return new PagedOutput<BankAccountOutput>(items, totalCount);
    }

    public async Task<Result<BankAccountOutput>> GetAsync(
        BankAccountId id,
        CancellationToken cancellationToken
    )
    {
        var output = await _dbContext
            .BankAccounts.Where(b => b.Id == id)
            .Select(b => new BankAccountOutput(
                b.Id,
                b.Type,
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
                b.FundingBankAccountId,
                b.Bic,
                b.BankName,
                b.AccountHolderName,
                b.CurrencyCode,
                b.ImporterKey,
                b.AccountId,
                b.CounterpartyId,
                b.CreatedAt,
                b.UpdatedAt
            ))
            .FirstOrDefaultAsync(cancellationToken);
        return output is null ? new NotFoundError("BankAccount", id.Value.ToString()) : output;
    }

    public async Task<Result<UpdateBankAccountInput>> GetSnapshotAsync(
        BankAccountId id,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => b.Id == id)
            .Select(b => new UpdateBankAccountInput
            {
                Type = b.Type,
                Iban = b.Iban,
                AccountNumber = b.AccountNumber,
                CardIdentifier = b.CardIdentifier,
                FundingBankAccountId = b.FundingBankAccountId,
                Bic = b.Bic,
                BankName = b.BankName,
                AccountHolderName = b.AccountHolderName,
                CurrencyCode = b.CurrencyCode,
                ImporterKey = b.ImporterKey,
                AccountId = b.AccountId,
                CounterpartyId = b.CounterpartyId,
            })
            .FirstOrDefaultAsync(cancellationToken);
        return snapshot is null ? new NotFoundError("BankAccount", id.Value.ToString()) : snapshot;
    }

    public async Task<Result<BankAccountOutput>> CreateAsync(
        CreateBankAccountInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        var iban = BankAccountIdentifiers.Normalize(input.Iban);
        var accountNumber = BankAccountIdentifiers.Normalize(input.AccountNumber);
        var cardIdentifier = BankAccountIdentifiers.Normalize(input.CardIdentifier);
        var bic = input.Bic.TrimToNull();
        var bankName = input.BankName.TrimToNull();
        var accountHolderName = input.AccountHolderName.TrimToNull();
        var importerKey = input.ImporterKey.TrimToNull();

        var ownershipCheck = EnsureOwnershipXor(input.AccountId, input.CounterpartyId);
        if (ownershipCheck.IsFailure)
            return ownershipCheck.Error;

        var typeCheck = EnsureValidForType(
            input.Type,
            iban,
            accountNumber,
            cardIdentifier,
            input.AccountId
        );
        if (typeCheck.IsFailure)
            return typeCheck.Error;

        var currencyCheck = EnsureCurrencyWhenOwned(input.AccountId, input.CurrencyCode);
        if (currencyCheck.IsFailure)
            return currencyCheck.Error;

        var importerCheck = EnsureImporterMatchesType(importerKey, input.Type);
        if (importerCheck.IsFailure)
            return importerCheck.Error;

        var referencesCheck = await EnsureReferencedRowsExistAsync(
            input.CurrencyCode,
            input.AccountId,
            input.CounterpartyId,
            cancellationToken
        );
        if (referencesCheck.IsFailure)
            return referencesCheck.Error;

        var fundingCheck = await EnsureFundingAccountAsync(
            input.FundingBankAccountId,
            input.Type,
            selfId: null,
            cancellationToken
        );
        if (fundingCheck.IsFailure)
            return fundingCheck.Error;

        var identifierCheck = await EnsureIdentifiersAvailableAsync(
            [iban, accountNumber, cardIdentifier],
            excludingId: null,
            cancellationToken
        );
        if (identifierCheck.IsFailure)
            return identifierCheck.Error;

        var slotCheck = await EnsureAccountSlotAvailableAsync(
            input.AccountId,
            excludingId: null,
            cancellationToken
        );
        if (slotCheck.IsFailure)
            return slotCheck.Error;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var bankAccount = new BankAccount
        {
            Id = new BankAccountId(Guid.CreateVersion7()),
            Type = input.Type,
            Iban = iban,
            AccountNumber = accountNumber,
            CardIdentifier = cardIdentifier,
            FundingBankAccountId = input.FundingBankAccountId,
            Bic = bic,
            BankName = bankName,
            AccountHolderName = accountHolderName,
            CurrencyCode = input.CurrencyCode,
            ImporterKey = importerKey,
            AccountId = input.AccountId,
            CounterpartyId = input.CounterpartyId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _dbContext.BankAccounts.Add(bankAccount);
        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return ToOutput(bankAccount);
    }

    public async Task<Result<BankAccountOutput>> UpdateAsync(
        BankAccountId id,
        UpdateBankAccountInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        var bankAccount = await _dbContext.BankAccounts.FirstOrDefaultAsync(
            b => b.Id == id,
            cancellationToken
        );
        if (bankAccount is null)
        {
            return new NotFoundError("BankAccount", id.Value.ToString());
        }

        var iban = BankAccountIdentifiers.Normalize(input.Iban);
        var accountNumber = BankAccountIdentifiers.Normalize(input.AccountNumber);
        var cardIdentifier = BankAccountIdentifiers.Normalize(input.CardIdentifier);
        var bic = input.Bic.TrimToNull();
        var bankName = input.BankName.TrimToNull();
        var accountHolderName = input.AccountHolderName.TrimToNull();
        var importerKey = input.ImporterKey.TrimToNull();

        var ownershipCheck = EnsureOwnershipXor(input.AccountId, input.CounterpartyId);
        if (ownershipCheck.IsFailure)
            return ownershipCheck.Error;

        var typeCheck = EnsureValidForType(
            input.Type,
            iban,
            accountNumber,
            cardIdentifier,
            input.AccountId
        );
        if (typeCheck.IsFailure)
            return typeCheck.Error;

        var currencyCheck = EnsureCurrencyWhenOwned(input.AccountId, input.CurrencyCode);
        if (currencyCheck.IsFailure)
            return currencyCheck.Error;

        var importerCheck = EnsureImporterMatchesType(importerKey, input.Type);
        if (importerCheck.IsFailure)
            return importerCheck.Error;

        var referencesCheck = await EnsureReferencedRowsExistAsync(
            input.CurrencyCode,
            input.AccountId,
            input.CounterpartyId,
            cancellationToken
        );
        if (referencesCheck.IsFailure)
            return referencesCheck.Error;

        var fundingCheck = await EnsureFundingAccountAsync(
            input.FundingBankAccountId,
            input.Type,
            selfId: id,
            cancellationToken
        );
        if (fundingCheck.IsFailure)
            return fundingCheck.Error;

        var identifierCheck = await EnsureIdentifiersAvailableAsync(
            [iban, accountNumber, cardIdentifier],
            excludingId: id,
            cancellationToken
        );
        if (identifierCheck.IsFailure)
            return identifierCheck.Error;

        var slotCheck = await EnsureAccountSlotAvailableAsync(
            input.AccountId,
            excludingId: id,
            cancellationToken
        );
        if (slotCheck.IsFailure)
            return slotCheck.Error;

        bankAccount.Type = input.Type;
        bankAccount.Iban = iban;
        bankAccount.AccountNumber = accountNumber;
        bankAccount.CardIdentifier = cardIdentifier;
        bankAccount.FundingBankAccountId = input.FundingBankAccountId;
        bankAccount.Bic = bic;
        bankAccount.BankName = bankName;
        bankAccount.AccountHolderName = accountHolderName;
        bankAccount.CurrencyCode = input.CurrencyCode;
        bankAccount.ImporterKey = importerKey;
        bankAccount.AccountId = input.AccountId;
        bankAccount.CounterpartyId = input.CounterpartyId;
        bankAccount.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return ToOutput(bankAccount);
    }

    public Task<Result> DeleteAsync(BankAccountId id, CancellationToken cancellationToken) =>
        _dbContext
            .BankAccounts.Where(c => c.Id == id)
            .DeleteSingleAndCatchAsync("BankAccount", id.Value.ToString(), cancellationToken);

    private static BankAccountOutput ToOutput(BankAccount bankAccount) =>
        new(
            bankAccount.Id,
            bankAccount.Type,
            bankAccount.Iban,
            bankAccount.AccountNumber,
            bankAccount.CardIdentifier,
            bankAccount.FundingBankAccountId,
            bankAccount.Bic,
            bankAccount.BankName,
            bankAccount.AccountHolderName,
            bankAccount.CurrencyCode,
            bankAccount.ImporterKey,
            bankAccount.AccountId,
            bankAccount.CounterpartyId,
            bankAccount.CreatedAt,
            bankAccount.UpdatedAt
        );

    private static Result EnsureOwnershipXor(AccountId? accountId, CounterpartyId? counterpartyId)
    {
        var hasAccount = accountId.HasValue;
        var hasCounterparty = counterpartyId.HasValue;
        if (hasAccount == hasCounterparty)
        {
            return new InvariantError(
                ErrorCodes.BankAccountOwnershipXor,
                "A BankAccount must reference exactly one of AccountId or CounterpartyId."
            );
        }

        return Result.Success;
    }

    private static Result EnsureValidForType(
        BankAccountType type,
        string? iban,
        string? accountNumber,
        string? cardIdentifier,
        AccountId? accountId
    )
    {
        switch (type)
        {
            case BankAccountType.Current:
                if (iban is null)
                {
                    return new InvariantError(
                        ErrorCodes.BankAccountIdentifierMissing,
                        "A Current BankAccount requires an Iban."
                    );
                }
                break;
            case BankAccountType.Savings:
                if (iban is null && accountNumber is null)
                {
                    return new InvariantError(
                        ErrorCodes.BankAccountIdentifierMissing,
                        "A Savings BankAccount requires an Iban or AccountNumber."
                    );
                }
                break;
            case BankAccountType.Card:
                if (cardIdentifier is null)
                {
                    return new InvariantError(
                        ErrorCodes.BankAccountIdentifierMissing,
                        "A Card BankAccount requires a CardIdentifier."
                    );
                }
                if (!accountId.HasValue)
                {
                    return new InvariantError(
                        ErrorCodes.BankAccountCardOwnedOnly,
                        "A Card BankAccount must be owned by an Account (counterparty Cards are not supported)."
                    );
                }
                break;
            default:
                return new InvariantError(
                    ErrorCodes.RequestInvalid,
                    $"Unknown BankAccountType '{type}'."
                );
        }

        return Result.Success;
    }

    private static Result EnsureCurrencyWhenOwned(AccountId? accountId, CurrencyCode? currencyCode)
    {
        if (accountId.HasValue && currencyCode is null)
        {
            return new InvariantError(
                ErrorCodes.BankAccountCurrencyRequiredWhenOwned,
                "A BankAccount that represents one of your own Accounts must have a CurrencyCode."
            );
        }

        return Result.Success;
    }

    private Result EnsureImporterMatchesType(string? importerKey, BankAccountType type)
    {
        if (importerKey is null)
            return Result.Success;

        if (!_extractorsByKey.TryGetValue(importerKey, out var extractor))
        {
            return new InvariantError(
                ErrorCodes.BankAccountImporterUnknown,
                $"No extractor is registered for ImporterKey '{importerKey}'."
            );
        }

        if (extractor.SupportedType != type)
        {
            return new InvariantError(
                ErrorCodes.BankAccountImporterTypeMismatch,
                $"Importer '{importerKey}' supports BankAccountType '{extractor.SupportedType}', "
                    + $"which does not match this BankAccount's Type '{type}'."
            );
        }

        return Result.Success;
    }

    private async Task<Result> EnsureReferencedRowsExistAsync(
        CurrencyCode? currencyCode,
        AccountId? accountId,
        CounterpartyId? counterpartyId,
        CancellationToken cancellationToken
    )
    {
        if (currencyCode is { } code)
        {
            var currency = await _currencyService.GetAsync(code, cancellationToken);
            if (currency.IsFailure)
            {
                return currency.Error;
            }
        }

        if (accountId is { } aid)
        {
            var accountExists = await _dbContext
                .Accounts.Where(a => a.Id == aid)
                .EnsureExistsAsync("Account", aid.Value.ToString(), cancellationToken);
            if (accountExists.IsFailure)
                return accountExists.Error;
        }

        if (counterpartyId is { } cid)
        {
            var counterpartyExists = await _dbContext
                .Counterparties.Where(c => c.Id == cid)
                .EnsureExistsAsync("Counterparty", cid.Value.ToString(), cancellationToken);
            if (counterpartyExists.IsFailure)
                return counterpartyExists.Error;
        }

        return Result.Success;
    }

    // The CHECK constraint enforces card-only and non-self; the remaining rules (the target must
    // be a Current BankAccount you own) are validated here so they surface as a request error
    // rather than a database failure (ADR 0038).
    private async Task<Result> EnsureFundingAccountAsync(
        BankAccountId? fundingBankAccountId,
        BankAccountType type,
        BankAccountId? selfId,
        CancellationToken cancellationToken
    )
    {
        if (fundingBankAccountId is not { } fundingId)
            return Result.Success;

        if (type is not BankAccountType.Card)
        {
            return new InvariantError(
                ErrorCodes.BankAccountFundingInvalid,
                "Only a Card BankAccount can reference a funding BankAccount."
            );
        }

        if (selfId == fundingId)
        {
            return new InvariantError(
                ErrorCodes.BankAccountFundingInvalid,
                "A BankAccount cannot be its own funding BankAccount."
            );
        }

        var funding = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => b.Id == fundingId)
            .Select(b => new { b.Type, b.AccountId })
            .FirstOrDefaultAsync(cancellationToken);
        if (funding is null)
            return new NotFoundError("BankAccount", fundingId.Value.ToString());

        if (funding.Type is not BankAccountType.Current || funding.AccountId is null)
        {
            return new InvariantError(
                ErrorCodes.BankAccountFundingInvalid,
                "A funding BankAccount must be a Current BankAccount that you own."
            );
        }

        return Result.Success;
    }

    // The unique indexes refuse a value repeated within one column; this also refuses one repeated
    // across columns (ADR 0042), and names the value instead of a generic uniqueness conflict.
    private async Task<Result> EnsureIdentifiersAvailableAsync(
        IReadOnlyList<string?> identifiers,
        BankAccountId? excludingId,
        CancellationToken cancellationToken
    )
    {
        var values = identifiers.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (values.Count == 0)
            return Result.Success;

        var holders = await _dbContext
            .BankAccounts.Where(b => excludingId == null || b.Id != excludingId)
            .Where(b =>
                values.Contains(b.Iban!)
                || values.Contains(b.AccountNumber!)
                || values.Contains(b.CardIdentifier!)
            )
            .Select(b => new
            {
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
            })
            .ToListAsync(cancellationToken);
        var taken = values.FirstOrDefault(value =>
            holders.Any(h =>
                h.Iban == value || h.AccountNumber == value || h.CardIdentifier == value
            )
        );
        if (taken is not null)
        {
            return new ConflictError(
                ErrorCodes.BankAccountIdentifierTaken,
                $"Another BankAccount already uses '{taken}'."
            );
        }

        return Result.Success;
    }

    private async Task<Result> EnsureAccountSlotAvailableAsync(
        AccountId? accountId,
        BankAccountId? excludingId,
        CancellationToken cancellationToken
    )
    {
        if (accountId is null)
        {
            return Result.Success;
        }

        var taken = await _dbContext.BankAccounts.AnyAsync(
            b => b.AccountId == accountId && (excludingId == null || b.Id != excludingId),
            cancellationToken
        );
        if (taken)
        {
            return new ConflictError(
                ErrorCodes.BankAccountSlotTaken,
                "A BankAccount for that Account already exists."
            );
        }

        return Result.Success;
    }
}
