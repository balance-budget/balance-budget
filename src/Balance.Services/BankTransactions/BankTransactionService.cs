using System.Diagnostics;
using System.Globalization;
using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Services.Contracts;
using Balance.Services.Helpers;
using Balance.Services.Suggestions;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.BankTransactions;

internal sealed class BankTransactionService : IBankTransactionService
{
    private readonly BalanceDbContext _dbContext;
    private readonly ICurrencyService _currencyService;
    private readonly IBankTransactionAttachService _attachService;
    private readonly SuggestionService _suggestionService;
    private readonly TimeProvider _timeProvider;

    public BankTransactionService(
        BalanceDbContext dbContext,
        ICurrencyService currencyService,
        IBankTransactionAttachService attachService,
        SuggestionService suggestionService,
        TimeProvider timeProvider
    )
    {
        _dbContext = dbContext;
        _currencyService = currencyService;
        _attachService = attachService;
        _suggestionService = suggestionService;
        _timeProvider = timeProvider;
    }

    public async Task<PagedOutput<BankTransactionOutput>> ListAsync(
        int skip,
        int take,
        BankTransactionListFilter filter,
        string? search,
        CancellationToken cancellationToken
    )
    {
        IQueryable<BankTransaction> filtered = filter switch
        {
            BankTransactionListFilter.Inbox => _dbContext.BankTransactions.Where(b =>
                b.DismissedAt == null && b.JournalEntryId == null
            ),
            BankTransactionListFilter.Matched => _dbContext.BankTransactions.Where(b =>
                b.JournalEntryId != null
            ),
            BankTransactionListFilter.Dismissed => _dbContext.BankTransactions.Where(b =>
                b.DismissedAt != null
            ),
            BankTransactionListFilter.All => _dbContext.BankTransactions,
            _ => throw new UnreachableException($"Unknown BankTransactionListFilter '{filter}'."),
        };

        var needle = search?.Trim();
        if (!string.IsNullOrEmpty(needle))
        {
            var pattern = LikePattern.Contains(needle);
            filtered = filtered.Where(b =>
                DbFunction.CaseInsensitiveLike(b.Description, pattern)
                || (
                    b.CounterpartyName != null
                    && DbFunction.CaseInsensitiveLike(b.CounterpartyName, pattern)
                )
            );
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var ordered = filter switch
        {
            BankTransactionListFilter.Inbox => filtered
                .OrderBy(b => b.BookingDate)
                .ThenBy(b => b.CreatedAt),
            BankTransactionListFilter.Dismissed => filtered.OrderByDescending(b => b.DismissedAt),
            _ => filtered.OrderByDescending(b => b.BookingDate).ThenByDescending(b => b.CreatedAt),
        };

        var page = await ordered
            .AsNoTracking()
            .Skip(skip)
            .Take(take)
            .Select(BankTransactionProjections.ToOutput)
            .ToListAsync(cancellationToken);

        var counterSides = await CounterSideBankAccounts.LoadAsync(
            _dbContext,
            page.Select(r => r.CounterpartyAccountNumber),
            cancellationToken
        );
        var rows = page.Select(r =>
                r with
                {
                    CounterSideBankAccount = counterSides.For(r.CounterpartyAccountNumber),
                }
            )
            .ToList();

        // Hints and Suggestions only apply to rows still in the Inbox.
        if (filter != BankTransactionListFilter.Inbox || rows.Count == 0)
            return new PagedOutput<BankTransactionOutput>(rows, totalCount);

        var enrichment = await EnrichInboxRowsAsync(
            rows.Select(r => new InboxRow(
                    r.Id,
                    r.BankAccountId,
                    r.Money,
                    r.Description,
                    r.CounterpartyName,
                    r.CounterSideBankAccount
                ))
                .ToList(),
            cancellationToken
        );
        return new PagedOutput<BankTransactionOutput>(
            rows.Select(r =>
                    r with
                    {
                        AttachMatches = enrichment.AttachMatches.GetValueOrDefault(r.Id, []),
                        LoanPaymentHint = enrichment.LoanHints.GetValueOrDefault(r.Id),
                        Suggestion = enrichment.Suggestions.GetValueOrDefault(r.Id),
                    }
                )
                .ToList(),
            totalCount
        );
    }

    /// <summary>
    /// The Attach matches, Loan payment hint and Suggestion for a set of Inbox rows. A row with
    /// any Attach match or a Loan payment hint already has an exact exit, so it gets no
    /// Suggestion (ADR-0044).
    /// </summary>
    private async Task<InboxEnrichment> EnrichInboxRowsAsync(
        IReadOnlyList<InboxRow> rows,
        CancellationToken cancellationToken
    )
    {
        var attachMatches = await _attachService.ComputeMatchesAsync(
            rows.Select(r => r.Id).ToList(),
            cancellationToken
        );
        var loanHints = await ComputeLoanPaymentHintsAsync(
            rows.Select(r => (r.Id, r.Money, r.CounterSide)),
            cancellationToken
        );
        var suggestions = await _suggestionService.SuggestAsync(
            rows.Where(r => !attachMatches.ContainsKey(r.Id) && !loanHints.ContainsKey(r.Id))
                .Select(r => new SuggestionRow(
                    r.Id,
                    r.BankAccountId,
                    r.Money.CurrencyCode,
                    r.Description,
                    r.CounterpartyName,
                    r.CounterSide
                ))
                .ToList(),
            cancellationToken
        );
        return new InboxEnrichment(attachMatches, loanHints, suggestions);
    }

    /// <summary>
    /// Loan-payment hints for one Inbox page (ADR-0025): a debit whose Counter-side BankAccount
    /// belongs to a counterparty that is some Loan's lender gets pointed at that loan's
    /// categorize mode. Resolved in one batch query; ambiguity (several loans at the same
    /// lender) yields no hint, mirroring the Attach hint's "exactly one match" stance.
    /// </summary>
    private async Task<
        Dictionary<BankTransactionId, LoanPaymentHintOutput>
    > ComputeLoanPaymentHintsAsync(
        IEnumerable<(
            BankTransactionId Id,
            Money Money,
            CounterSideBankAccountOutput? CounterSideBankAccount
        )> rows,
        CancellationToken cancellationToken
    )
    {
        var rowList = rows.ToList();
        var lenderIds = rowList
            .Where(r => r.Money.Amount < 0)
            .Select(r => r.CounterSideBankAccount?.CounterpartyId)
            .OfType<CounterpartyId>()
            .Distinct()
            .ToList();
        if (lenderIds.Count == 0)
            return [];

        var lenderLoans = await _dbContext
            .Loans.AsNoTracking()
            .Where(l => lenderIds.Contains(l.LenderCounterpartyId))
            .Select(l => new
            {
                l.LenderCounterpartyId,
                l.Id,
                l.Name,
            })
            .ToListAsync(cancellationToken);
        if (lenderLoans.Count == 0)
            return [];

        var hintsByLender = lenderLoans
            .GroupBy(x => x.LenderCounterpartyId)
            .Where(g => g.Select(x => x.Id).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => new LoanPaymentHintOutput(g.First().Id, g.First().Name));

        var hints = new Dictionary<BankTransactionId, LoanPaymentHintOutput>();
        foreach (var row in rowList)
        {
            if (
                row.Money.Amount < 0
                && row.CounterSideBankAccount?.CounterpartyId is { } lenderId
                && hintsByLender.TryGetValue(lenderId, out var hint)
            )
            {
                hints[row.Id] = hint;
            }
        }

        return hints;
    }

    public async Task<Result<BankTransactionDetailOutput>> GetAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    )
    {
        var output = await _dbContext
            .BankTransactions.AsNoTracking()
            .Where(b => b.Id == id)
            .Select(BankTransactionProjections.ToDetailOutput)
            .FirstOrDefaultAsync(cancellationToken);
        if (output is null)
            return new NotFoundError("BankTransaction", id.Value.ToString());

        var counterSides = await CounterSideBankAccounts.LoadAsync(
            _dbContext,
            [output.CounterpartyAccountNumber],
            cancellationToken
        );
        output = output with
        {
            CounterSideBankAccount = counterSides.For(output.CounterpartyAccountNumber),
        };
        if (output.JournalEntryId is not null || output.DismissedAt is not null)
            return output;

        var enrichment = await EnrichInboxRowsAsync(
            [
                new InboxRow(
                    output.Id,
                    output.BankAccountId,
                    output.Money,
                    output.Description,
                    output.CounterpartyName,
                    output.CounterSideBankAccount
                ),
            ],
            cancellationToken
        );
        return output with
        {
            AttachMatches = enrichment.AttachMatches.GetValueOrDefault(output.Id, []),
            LoanPaymentHint = enrichment.LoanHints.GetValueOrDefault(output.Id),
            Suggestion = enrichment.Suggestions.GetValueOrDefault(output.Id),
        };
    }

    public async Task<Result<BankTransactionOutput>> CreateAsync(
        CreateBankTransactionInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Amount == 0)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionAmountZero,
                "BankTransaction Amount must be non-zero."
            );
        }

        var currency = await _currencyService.GetAsync(input.CurrencyCode, cancellationToken);
        if (currency.IsFailure)
        {
            return currency.Error;
        }

        var bankAccount = await _dbContext
            .BankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == input.BankAccountId, cancellationToken);
        if (bankAccount is null)
        {
            return new NotFoundError("BankAccount", input.BankAccountId.Value.ToString());
        }

        if (bankAccount.AccountId is null)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionRequiresOwnAccount,
                "BankTransactions can only be created on one of your own BankAccounts "
                    + "(BankAccount.AccountId must be set)."
            );
        }

        var rawSource = BuildManualRawSource(input);
        var rowHash = RowHasher.Hash(rawSource);

        var bankTransaction = new BankTransaction
        {
            Id = new BankTransactionId(Guid.CreateVersion7()),
            BankAccountId = input.BankAccountId,
            BookingDate = input.BookingDate,
            Money = new Money(input.Amount, input.CurrencyCode),
            Description = input.Description,
            CounterpartyName = input.CounterpartyName,
            CounterpartyAccountNumber = BankAccountIdentifiers.Normalize(
                input.CounterpartyAccountNumber
            ),
            RawSource = rawSource,
            RowHash = rowHash,
        };

        _dbContext.BankTransactions.Add(bankTransaction);
        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return await ToOutputAsync(bankTransaction, cancellationToken);
    }

    private static string BuildManualRawSource(CreateBankTransactionInput input) =>
        string.Join(
            '\n',
            "manual",
            input.BankAccountId.Value.ToString("D", CultureInfo.InvariantCulture),
            input.BookingDate.ToString("O", CultureInfo.InvariantCulture),
            input.Amount.ToString(CultureInfo.InvariantCulture),
            input.CurrencyCode.Value,
            input.Description,
            input.CounterpartyName ?? string.Empty,
            input.CounterpartyAccountNumber ?? string.Empty
        );

    public Task<Result> DeleteAsync(BankTransactionId id, CancellationToken cancellationToken) =>
        _dbContext
            .BankTransactions.Where(c => c.Id == id)
            .DeleteSingleAndCatchAsync("BankTransaction", id.Value.ToString(), cancellationToken);

    public async Task<Result<BankTransactionOutput>> DismissAsync(
        BankTransactionId id,
        string reason,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reason);

        var trimmed = reason.Trim();
        if (trimmed.Length == 0)
        {
            return new InvariantError(
                ErrorCodes.RequestInvalid,
                "Dismissal reason must not be empty."
            );
        }

        var bankTransaction = await _dbContext.BankTransactions.FirstOrDefaultAsync(
            b => b.Id == id,
            cancellationToken
        );
        if (bankTransaction is null)
        {
            return new NotFoundError("BankTransaction", id.Value.ToString());
        }

        if (bankTransaction.DismissedAt is not null)
        {
            return new ConflictError(
                ErrorCodes.BankTransactionAlreadyDismissed,
                "BankTransaction is already dismissed."
            );
        }

        if (bankTransaction.JournalEntryId is not null)
        {
            return new ConflictError(
                ErrorCodes.BankTransactionAlreadyCategorized,
                "BankTransaction has a JournalEntry and cannot be dismissed. "
                    + "Delete the JournalEntry first."
            );
        }

        bankTransaction.DismissedAt = _timeProvider.GetUtcNow().UtcDateTime;
        bankTransaction.DismissedReason = trimmed;

        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return await ToOutputAsync(bankTransaction, cancellationToken);
    }

    public async Task<Result<BankTransactionOutput>> UndismissAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    )
    {
        var bankTransaction = await _dbContext.BankTransactions.FirstOrDefaultAsync(
            b => b.Id == id,
            cancellationToken
        );
        if (bankTransaction is null)
        {
            return new NotFoundError("BankTransaction", id.Value.ToString());
        }

        if (bankTransaction.DismissedAt is null)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionNotDismissed,
                "BankTransaction is not currently dismissed."
            );
        }

        bankTransaction.DismissedAt = null;
        bankTransaction.DismissedReason = null;

        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return await ToOutputAsync(bankTransaction, cancellationToken);
    }

    private async Task<BankTransactionOutput> ToOutputAsync(
        BankTransaction bankTransaction,
        CancellationToken cancellationToken
    )
    {
        var counterSides = await CounterSideBankAccounts.LoadAsync(
            _dbContext,
            [bankTransaction.CounterpartyAccountNumber],
            cancellationToken
        );
        return BankTransactionProjections.ToOutputInMemory(bankTransaction) with
        {
            CounterSideBankAccount = counterSides.For(bankTransaction.CounterpartyAccountNumber),
        };
    }

    private sealed record InboxRow(
        BankTransactionId Id,
        BankAccountId BankAccountId,
        Money Money,
        string Description,
        string? CounterpartyName,
        CounterSideBankAccountOutput? CounterSide
    );

    private sealed record InboxEnrichment(
        IReadOnlyDictionary<BankTransactionId, IReadOnlyList<AttachMatchOutput>> AttachMatches,
        IReadOnlyDictionary<BankTransactionId, LoanPaymentHintOutput> LoanHints,
        IReadOnlyDictionary<BankTransactionId, SuggestionOutput> Suggestions
    );
}
