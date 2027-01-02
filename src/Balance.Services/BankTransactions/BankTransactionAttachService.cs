using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.BankTransactions;

internal sealed class BankTransactionAttachService : IBankTransactionAttachService
{
    /// <summary>
    /// The strict 7-day window for the auto-hint (ADR 0012 condition 4).
    /// </summary>
    private const int HintDateWindowDays = 7;

    private readonly BalanceDbContext _dbContext;
    private readonly IJournalEntryService _journalEntryService;

    public BankTransactionAttachService(
        BalanceDbContext dbContext,
        IJournalEntryService journalEntryService
    )
    {
        _dbContext = dbContext;
        _journalEntryService = journalEntryService;
    }

    public async Task<Result<JournalEntryDetailOutput>> AttachAsync(
        BankTransactionId id,
        JournalEntryId journalEntryId,
        CancellationToken cancellationToken
    )
    {
        var bankTransaction = await _dbContext.BankTransactions.FirstOrDefaultAsync(
            b => b.Id == id,
            cancellationToken
        );
        if (bankTransaction is null)
            return new NotFoundError("BankTransaction", id.Value.ToString());

        var entry = await _dbContext
            .JournalEntries.Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == journalEntryId, cancellationToken);
        if (entry is null)
            return new NotFoundError("JournalEntry", journalEntryId.Value.ToString());

        var bankAccount = await _dbContext.BankAccounts.FirstOrDefaultAsync(
            b => b.Id == bankTransaction.BankAccountId,
            cancellationToken
        );
        if (bankAccount is null || bankAccount.AccountId is null)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionRequiresOwnAccount,
                "BankTransaction's BankAccount must own an Account."
            );
        }

        var predicate = await EvaluatePredicateAsync(
            bankTransaction,
            bankAccount,
            entry,
            cancellationToken
        );
        if (predicate.IsFailure)
            return predicate.Error;

        var matchingLine = predicate.Value;

        bankTransaction.JournalEntryId = entry.Id;
        matchingLine.ReconciliationStatus = ReconciliationStatus.Cleared;
        _dbContext.Touch(entry);

        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return await _journalEntryService.GetAsync(entry.Id, cancellationToken);
    }

    public async Task<Result<JournalEntryDetailOutput>> DetachAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    )
    {
        var bankTransaction = await _dbContext.BankTransactions.FirstOrDefaultAsync(
            b => b.Id == id,
            cancellationToken
        );
        if (bankTransaction is null)
            return new NotFoundError("BankTransaction", id.Value.ToString());

        if (bankTransaction.JournalEntryId is not { } journalEntryId)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionNotAttached,
                "BankTransaction is not attached to a JournalEntry."
            );
        }

        var bankAccount = await _dbContext.BankAccounts.FirstOrDefaultAsync(
            b => b.Id == bankTransaction.BankAccountId,
            cancellationToken
        );
        if (bankAccount is null || bankAccount.AccountId is not { } bankSideAccountId)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionRequiresOwnAccount,
                "BankTransaction's BankAccount must own an Account."
            );
        }

        var entry = await _dbContext
            .JournalEntries.Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == journalEntryId, cancellationToken);
        if (entry is null)
            return new NotFoundError("JournalEntry", journalEntryId.Value.ToString());

        // Find the bank-side line on the same Account with matching Amount; flip Cleared → Uncleared.
        // Match by AccountId + Amount + currently-Cleared so multi-BT self-transfers detach the right
        // line (each BT's bank-side line is uniquely identified by its Amount on the bank-side Account).
        var matchingLine = entry.Lines.FirstOrDefault(l =>
            l.AccountId == bankSideAccountId
            && l.Amount == bankTransaction.Money.Amount
            && l.ReconciliationStatus == ReconciliationStatus.Cleared
        );

        bankTransaction.JournalEntryId = null;
        if (matchingLine is not null)
        {
            matchingLine.ReconciliationStatus = ReconciliationStatus.Uncleared;
        }
        _dbContext.Touch(entry);

        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return await _journalEntryService.GetAsync(entry.Id, cancellationToken);
    }

    public async Task<AttachMatchOutput?> ComputeHintAsync(
        BankTransactionId id,
        CancellationToken cancellationToken
    ) =>
        (await ComputeMatchesAsync([id], cancellationToken)).GetValueOrDefault(id) is [var hint]
            ? hint
            : null;

    public async Task<
        IReadOnlyDictionary<BankTransactionId, IReadOnlyList<AttachMatchOutput>>
    > ComputeMatchesAsync(
        IReadOnlyCollection<BankTransactionId> ids,
        CancellationToken cancellationToken
    )
    {
        var matches = new Dictionary<BankTransactionId, IReadOnlyList<AttachMatchOutput>>();
        if (ids.Count == 0)
            return matches;

        var bankTransactions = await _dbContext
            .BankTransactions.AsNoTracking()
            .Where(b => ids.Contains(b.Id) && b.JournalEntryId == null && b.DismissedAt == null)
            .ToListAsync(cancellationToken);
        if (bankTransactions.Count == 0)
            return matches;

        var bankAccountIds = bankTransactions.Select(b => b.BankAccountId).Distinct().ToList();
        var bankSideAccounts = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => bankAccountIds.Contains(b.Id) && b.AccountId != null)
            .ToDictionaryAsync(b => b.Id, b => b.AccountId!.Value, cancellationToken);

        var bankSideAccountIds = bankSideAccounts.Values.Distinct().ToList();
        var depositAccountIds = (
            await _dbContext
                .Loans.AsNoTracking()
                .Where(l =>
                    l.ConstructionDepositAccountId != null
                    && bankSideAccountIds.Contains(l.ConstructionDepositAccountId.Value)
                )
                .Select(l => l.ConstructionDepositAccountId!.Value)
                .ToListAsync(cancellationToken)
        ).ToHashSet();

        var counterSideAccounts = await LoadCounterSideAccountIdsAsync(
            bankTransactions,
            cancellationToken
        );

        foreach (var bankTransaction in bankTransactions)
        {
            if (!bankSideAccounts.TryGetValue(bankTransaction.BankAccountId, out var bankSideId))
                continue;

            var counterSideAccountId = bankTransaction.CounterpartyAccountNumber is { } number
                ? counterSideAccounts.GetValueOrDefault(number)
                : null;
            var isDepositAccount = depositAccountIds.Contains(bankSideId);
            if (counterSideAccountId is null && !isDepositAccount)
                continue;

            var candidates = await FindMatchingEntriesAsync(
                bankTransaction,
                bankSideId,
                counterSideAccountId,
                isDepositAccount,
                cancellationToken
            );
            if (candidates.Count > 0)
                matches[bankTransaction.Id] = candidates;
        }

        return matches;
    }

    public async Task<Result<IReadOnlyList<AttachCandidateOutput>>> ListCandidatesAsync(
        BankTransactionId id,
        int dateWindowDays,
        CancellationToken cancellationToken
    )
    {
        if (dateWindowDays < 0)
        {
            return new InvariantError(
                ErrorCodes.RequestInvalid,
                "dateWindowDays must be non-negative."
            );
        }

        var bankTransaction = await _dbContext
            .BankTransactions.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (bankTransaction is null)
            return new NotFoundError("BankTransaction", id.Value.ToString());

        var bankAccount = await _dbContext
            .BankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == bankTransaction.BankAccountId, cancellationToken);
        if (bankAccount is null || bankAccount.AccountId is not { } bankSideAccountId)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionRequiresOwnAccount,
                "BankTransaction's BankAccount must own an Account."
            );
        }

        var matches = await FindCandidateEntriesAsync(
            bankTransaction,
            bankSideAccountId,
            dateWindowDays,
            cancellationToken
        );
        return new Result<IReadOnlyList<AttachCandidateOutput>>(matches);
    }

    /// <summary>
    /// Walks the seven predicate conditions from ADR 0012. Returns the matching <c>JournalLine</c>
    /// on success — the bank-side <c>Uncleared</c> line that Attach will flip to <c>Cleared</c>.
    /// Failures surface as <c>InvariantError</c> with stable codes so the SPA can distinguish
    /// "wrong shape" (silent — no hint shown) from "user-explicit attempt failed" (toast).
    /// </summary>
    private async Task<Result<JournalLine>> EvaluatePredicateAsync(
        BankTransaction bankTransaction,
        BankAccount bankAccount,
        JournalEntry entry,
        CancellationToken cancellationToken
    )
    {
        // (1) BT must be uncategorized and not dismissed.
        if (bankTransaction.JournalEntryId is not null)
        {
            return new ConflictError(
                ErrorCodes.BankTransactionAlreadyCategorized,
                "BankTransaction is already attached to a JournalEntry."
            );
        }
        if (bankTransaction.DismissedAt is not null)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionDismissed,
                "BankTransaction is dismissed; undismiss before attaching."
            );
        }

        if (bankAccount.AccountId is not { } bankSideAccountId)
        {
            return new InvariantError(
                ErrorCodes.BankTransactionRequiresOwnAccount,
                "BankTransaction must originate from a BankAccount that owns an Account."
            );
        }

        // (4) |BT.BookingDate - JE.Date| <= 7 days.
        if (
            Math.Abs(bankTransaction.BookingDate.DayNumber - entry.Date.DayNumber)
            > HintDateWindowDays
        )
        {
            return new InvariantError(
                ErrorCodes.AttachPredicateFailed,
                $"JournalEntry date is more than {HintDateWindowDays} days from the BankTransaction's BookingDate."
            );
        }

        // Load Account currency/type info for every line on the entry so we can vet (2), (5), (6).
        var accountIds = entry.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _dbContext
            .Accounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        // Load BankAccounts keyed by AccountId (every Account has at most one). (6) requires every
        // line's Account to have a backing BankAccount, i.e. own-Account.
        var bankAccountsByAccountId = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => b.AccountId != null && accountIds.Contains(b.AccountId!.Value))
            .ToDictionaryAsync(b => b.AccountId!.Value, cancellationToken);

        // (2) find L1: Uncleared, on the bank-side Account, amount matches BT.Amount.
        // The sign-aligned-in-the-focal-account-frame rule: positive BT = money in to BankAccount,
        // which on an Asset line is a positive (debit) Amount, on a Liability line is a negative
        // (credit) Amount. With the line-Amount convention used in the codebase (+ for asset
        // debit, - for asset credit; symmetric for liability), a bank-side line whose Amount
        // equals BT.Amount captures both senses uniformly because the BT.Amount sign already
        // encodes the in/out direction for the owning Account.
        //
        // Raw amount equality is deliberate (not a missing AccountSignConvention consult): the
        // counter-side line was created in the Categorization flow as a verbatim copy of the first
        // BT's Amount, so a self-transfer matches iff the two bank statements report equal-and-
        // opposite signed amounts. This holds when both extractors emit the "money-in-positive"
        // convention; for Liability-backed own-Accounts (Card pay-downs) it relies on ING's
        // credit-card CSV signing the DirectDebit row opposite to the funding current-account row.
        // That cross-statement invariant is treated as known-good — if revisited, pin it with a
        // Current->Card round-trip integration test rather than changing this predicate.
        var candidateLines = entry
            .Lines.Where(l =>
                l.AccountId == bankSideAccountId
                && l.ReconciliationStatus == ReconciliationStatus.Uncleared
                && l.Amount == bankTransaction.Money.Amount
            )
            .ToList();
        if (candidateLines.Count == 0)
        {
            return new InvariantError(
                ErrorCodes.AttachPredicateFailed,
                "JournalEntry has no Uncleared line on the BankTransaction's Account with a matching Amount."
            );
        }
        if (candidateLines.Count > 1)
        {
            return new InvariantError(
                ErrorCodes.AttachPredicateFailed,
                "JournalEntry has more than one Uncleared line that could match — ambiguous."
            );
        }
        var l1 = candidateLines[0];

        // (5) currency match: the bank-side line's Account currency == BT currency.
        if (!accounts.TryGetValue(l1.AccountId, out var l1Account))
        {
            return new InvariantError(
                ErrorCodes.AttachPredicateFailed,
                "Bank-side Account vanished mid-validation."
            );
        }
        if (l1Account.CurrencyCode.Value != bankTransaction.Money.CurrencyCode.Value)
        {
            return new InvariantError(
                ErrorCodes.AttachPredicateFailed,
                "Bank-side Account currency does not match BankTransaction currency."
            );
        }

        // The Attach relaxation (ADR-0037): a construction-phase Loan payment is the second
        // JournalEntry shape (alongside self-transfers) allowed to be referenced by more than one
        // BankTransaction. It is recognized purely structurally — the uniquely-matching Uncleared
        // line L1 sits on an Account some Loan references as its ConstructionDepositAccountId, and
        // the JE carries at least one LoanPartId-attributed line. When both hold, drop guards (6)
        // (every line own-Account) and (7) (CounterpartyId null); every other JE keeps the strict
        // self-transfer guard.
        var isLoanPaymentSettlement = await IsConstructionDepositSettlementAsync(
            l1,
            entry,
            cancellationToken
        );

        if (!isLoanPaymentSettlement)
        {
            // (7) JE.CounterpartyId is null.
            if (entry.CounterpartyId is not null)
            {
                return new InvariantError(
                    ErrorCodes.AttachPredicateFailed,
                    "JournalEntry has a Counterparty; only self-transfer entries can be attached."
                );
            }

            // (6) every line is on an own-Account (self-transfer shape guard).
            foreach (var line in entry.Lines)
            {
                if (!bankAccountsByAccountId.ContainsKey(line.AccountId))
                {
                    return new InvariantError(
                        ErrorCodes.AttachSelfTransferGuard,
                        "JournalEntry has a line whose Account is not backed by a BankAccount — "
                            + "only self-transfer entries (every line on an own-Account) accept Attach."
                    );
                }
            }

            // (3) there exists L2 on the same JE on the Account behind the BT's Counter-side
            // BankAccount, which must be one of your own.
            if (string.IsNullOrWhiteSpace(bankTransaction.CounterpartyAccountNumber))
            {
                return new InvariantError(
                    ErrorCodes.AttachPredicateFailed,
                    "BankTransaction has no CounterpartyAccountNumber — cannot match a counter-side line."
                );
            }

            var counterAccountId = await FindCounterSideAccountIdAsync(
                bankTransaction,
                cancellationToken
            );
            var hasCounterLine = entry.Lines.Any(l =>
                l.Id != l1.Id && counterAccountId is not null && l.AccountId == counterAccountId
            );
            if (!hasCounterLine)
            {
                return new InvariantError(
                    ErrorCodes.AttachPredicateFailed,
                    "JournalEntry has no line on the own Account the BT's CounterpartyAccountNumber names."
                );
            }
        }

        return new Result<JournalLine>(l1);
    }

    /// <summary>
    /// The structural recognizer for the ADR-0037 Attach relaxation: <paramref name="matchedLine"/>
    /// (the uniquely-matching Uncleared bank-side line) sits on an Account some Loan references as
    /// its <c>ConstructionDepositAccountId</c>, and the entry carries at least one
    /// <c>LoanPartId</c>-attributed line. Physically this can only match a construction-deposit
    /// settlement leg, so it never loosens Attach onto any other shape.
    /// </summary>
    private async Task<bool> IsConstructionDepositSettlementAsync(
        JournalLine matchedLine,
        JournalEntry entry,
        CancellationToken cancellationToken
    )
    {
        if (!entry.Lines.Any(l => l.LoanPartId is not null))
            return false;

        return await _dbContext.Loans.AnyAsync(
            l => l.ConstructionDepositAccountId == matchedLine.AccountId,
            cancellationToken
        );
    }

    /// <summary>
    /// Read-side equivalent of the predicate: enumerates every JournalEntry that satisfies all
    /// 7 conditions (the row's Attach matches), nearest date first.
    /// </summary>
    private async Task<IReadOnlyList<AttachMatchOutput>> FindMatchingEntriesAsync(
        BankTransaction bankTransaction,
        AccountId bankSideAccountId,
        AccountId? counterSideAccountId,
        bool isDepositAccount,
        CancellationToken cancellationToken
    )
    {
        // The self-transfer path pins the counter-side line to the own Account behind the row's
        // CounterpartyAccountNumber; the loan-payment settlement path (ADR-0037) needs none (the
        // Verrekening row carries none).
        var matches = new List<CandidateMatch>();
        if (counterSideAccountId is not null)
        {
            matches.AddRange(
                await FindSelfTransferCandidatesAsync(
                    bankTransaction,
                    bankSideAccountId,
                    HintDateWindowDays,
                    counterSideAccountId,
                    cancellationToken
                )
            );
        }
        if (isDepositAccount)
        {
            matches.AddRange(
                await FindLoanPaymentCandidatesAsync(
                    bankTransaction,
                    bankSideAccountId,
                    HintDateWindowDays,
                    cancellationToken
                )
            );
        }
        return matches
            .DistinctBy(m => m.Id)
            .OrderBy(m => Math.Abs(m.Date.DayNumber - bankTransaction.BookingDate.DayNumber))
            .ThenByDescending(m => m.Date)
            .Select(m => new AttachMatchOutput(
                m.Id,
                m.Date,
                m.Description,
                m.OtherAccountId,
                m.OtherAccountName
            ))
            .ToList();
    }

    /// <summary>
    /// Manual-picker variant of <see cref="FindMatchingEntriesAsync"/>: keeps the structural
    /// conditions (own-Account-only, currency match, available Uncleared bank-side slot) but
    /// drops the strict counter-side match — the user wants to see entries even when the row's
    /// CounterpartyAccountNumber names no own BankAccount. The date window is the user's choice; results are ordered by date proximity.
    /// </summary>
    private async Task<IReadOnlyList<AttachCandidateOutput>> FindCandidateEntriesAsync(
        BankTransaction bankTransaction,
        AccountId bankSideAccountId,
        int dateWindowDays,
        CancellationToken cancellationToken
    )
    {
        var matches = await FindSelfTransferCandidatesAsync(
            bankTransaction,
            bankSideAccountId,
            dateWindowDays,
            requiredCounterSideAccountId: null,
            cancellationToken
        );
        if (await IsConstructionDepositAccountAsync(bankSideAccountId, cancellationToken))
        {
            matches.AddRange(
                await FindLoanPaymentCandidatesAsync(
                    bankTransaction,
                    bankSideAccountId,
                    dateWindowDays,
                    cancellationToken
                )
            );
        }
        matches = matches.DistinctBy(m => m.Id).ToList();
        return matches
            .OrderBy(m => Math.Abs(m.Date.DayNumber - bankTransaction.BookingDate.DayNumber))
            .ThenByDescending(m => m.Date)
            .Select(m => new AttachCandidateOutput(
                m.Id,
                m.Date,
                m.Description,
                m.OtherAccountId,
                m.OtherAccountName,
                m.CounterAmount
            ))
            .ToList();
    }

    /// <summary>
    /// Shared engine behind the Inbox hint (<see cref="FindMatchingEntriesAsync"/>) and the manual
    /// JE-picker (<see cref="FindCandidateEntriesAsync"/>). Both must agree on the structural
    /// self-transfer predicate (own-Account-only, currency match, an available Uncleared bank-side
    /// line of matching amount); the only intended difference is whether the counter-side line is
    /// pinned to the BT's CounterpartyAccountNumber (the strict hint) or left free (the picker).
    /// Keeping them in one method is what keeps them from drifting apart.
    /// </summary>
    private async Task<List<CandidateMatch>> FindSelfTransferCandidatesAsync(
        BankTransaction bankTransaction,
        AccountId bankSideAccountId,
        int dateWindowDays,
        AccountId? requiredCounterSideAccountId,
        CancellationToken cancellationToken
    )
    {
        var minDate = bankTransaction.BookingDate.AddDays(-dateWindowDays);
        var maxDate = bankTransaction.BookingDate.AddDays(dateWindowDays);
        var amount = bankTransaction.Money.Amount;
        var currency = bankTransaction.Money.CurrencyCode.Value;

        // Candidate entries: date in window, no counterparty, with an Uncleared line on the
        // bank-side Account of the right amount. The structural own-Account guard is refined in
        // memory below (it would be ugly as raw EF).
        var query = _dbContext
            .JournalEntries.AsNoTracking()
            .Where(e =>
                e.CounterpartyId == null
                && e.Date >= minDate
                && e.Date <= maxDate
                && e.Lines.Any(l =>
                    l.AccountId == bankSideAccountId
                    && l.ReconciliationStatus == ReconciliationStatus.Uncleared
                    && l.Amount == amount
                )
            );

        // Strict hint only: the entry must also carry a line on the own Account behind the BT's
        // Counter-side BankAccount. The picker drops this so near-misses still surface.
        if (requiredCounterSideAccountId is { } counterAccountId)
            query = query.Where(e => e.Lines.Any(l => l.AccountId == counterAccountId));

        var candidates = await query
            .Select(e => new
            {
                e.Id,
                e.Date,
                e.Description,
                Lines = e
                    .Lines.Select(l => new
                    {
                        l.Id,
                        l.AccountId,
                        l.Amount,
                        l.ReconciliationStatus,
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
            return [];

        // Resolve own-Account guard + currency + counter-side name in memory.
        var allAccountIds = candidates
            .SelectMany(c => c.Lines.Select(l => l.AccountId))
            .Distinct()
            .ToList();
        var accounts = await _dbContext
            .Accounts.AsNoTracking()
            .Where(a => allAccountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var bankAccountsByAccountId = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b => b.AccountId != null && allAccountIds.Contains(b.AccountId!.Value))
            .ToDictionaryAsync(b => b.AccountId!.Value, cancellationToken);

        var matches = new List<CandidateMatch>();
        foreach (var candidate in candidates)
        {
            // Two lines that could both match is the same ambiguity Attach validation refuses,
            // so the entry is no candidate either (and SingleOrDefault would throw on it).
            var bankSideLines = candidate
                .Lines.Where(l =>
                    l.AccountId == bankSideAccountId
                    && l.ReconciliationStatus == ReconciliationStatus.Uncleared
                    && l.Amount == amount
                )
                .ToList();
            if (bankSideLines.Count != 1)
                continue;
            var l1 = bankSideLines[0];
            if (!accounts.TryGetValue(l1.AccountId, out var l1Account))
                continue;
            if (l1Account.CurrencyCode.Value != currency)
                continue;

            // every line on own-Account
            if (candidate.Lines.Any(l => !bankAccountsByAccountId.ContainsKey(l.AccountId)))
                continue;

            var counterLine = requiredCounterSideAccountId is { } required
                ? candidate.Lines.FirstOrDefault(l => l.Id != l1.Id && l.AccountId == required)
                : candidate.Lines.FirstOrDefault(l => l.Id != l1.Id);
            if (counterLine is null)
                continue;

            var otherAccount = accounts[counterLine.AccountId];
            matches.Add(
                new CandidateMatch(
                    candidate.Id,
                    candidate.Date,
                    candidate.Description,
                    counterLine.AccountId,
                    otherAccount.Name,
                    counterLine.Amount
                )
            );
        }
        return matches;
    }

    /// <summary>
    /// The own Account behind the BT's Counter-side BankAccount (ADR 0042): the BankAccount carrying
    /// the stored, canonical CounterpartyAccountNumber. Null when there is none or it belongs to a
    /// Counterparty.
    /// </summary>
    private async Task<AccountId?> FindCounterSideAccountIdAsync(
        BankTransaction bankTransaction,
        CancellationToken cancellationToken
    )
    {
        if (bankTransaction.CounterpartyAccountNumber is not { } counterpartyAccountNumber)
            return null;

        return await _dbContext
            .BankAccounts.WithIdentifier(counterpartyAccountNumber)
            .Select(b => b.AccountId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// <see cref="FindCounterSideAccountIdAsync"/> for a whole page of rows in one query, keyed by
    /// the canonical CounterpartyAccountNumber. Numbers owned by a Counterparty are left out.
    /// </summary>
    private async Task<Dictionary<string, AccountId?>> LoadCounterSideAccountIdsAsync(
        IEnumerable<BankTransaction> bankTransactions,
        CancellationToken cancellationToken
    )
    {
        var numbers = bankTransactions
            .Select(b => b.CounterpartyAccountNumber)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (numbers.Count == 0)
            return [];

        var owned = await _dbContext
            .BankAccounts.AsNoTracking()
            .Where(b =>
                b.AccountId != null
                && (
                    numbers.Contains(b.Iban!)
                    || numbers.Contains(b.AccountNumber!)
                    || numbers.Contains(b.CardIdentifier!)
                )
            )
            .Select(b => new
            {
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
                b.AccountId,
            })
            .ToListAsync(cancellationToken);

        var accountIds = new Dictionary<string, AccountId?>(StringComparer.Ordinal);
        foreach (var bankAccount in owned)
        {
            foreach (
                var identifier in new[]
                {
                    bankAccount.Iban,
                    bankAccount.AccountNumber,
                    bankAccount.CardIdentifier,
                }
            )
            {
                if (identifier is not null)
                    accountIds.TryAdd(identifier, bankAccount.AccountId);
            }
        }
        return accountIds;
    }

    private Task<bool> IsConstructionDepositAccountAsync(
        AccountId accountId,
        CancellationToken cancellationToken
    ) =>
        _dbContext.Loans.AnyAsync(
            l => l.ConstructionDepositAccountId == accountId,
            cancellationToken
        );

    /// <summary>
    /// Read-side twin of the ADR-0037 relaxation: construction-phase Loan payments whose deposit
    /// settlement leg (an Uncleared line on the BT's own Account, which some Loan references as its
    /// <c>ConstructionDepositAccountId</c>) matches the BT amount and currency, and which carry at
    /// least one <c>LoanPartId</c>-attributed line. Unlike the self-transfer path this drops the
    /// own-Account-only and counterparty-null guards, and needs no CounterpartyAccountNumber.
    /// </summary>
    private async Task<List<CandidateMatch>> FindLoanPaymentCandidatesAsync(
        BankTransaction bankTransaction,
        AccountId bankSideAccountId,
        int dateWindowDays,
        CancellationToken cancellationToken
    )
    {
        var minDate = bankTransaction.BookingDate.AddDays(-dateWindowDays);
        var maxDate = bankTransaction.BookingDate.AddDays(dateWindowDays);
        var amount = bankTransaction.Money.Amount;
        var currency = bankTransaction.Money.CurrencyCode.Value;

        var candidates = await _dbContext
            .JournalEntries.AsNoTracking()
            .Where(e =>
                e.Date >= minDate
                && e.Date <= maxDate
                && e.Lines.Any(l =>
                    l.AccountId == bankSideAccountId
                    && l.ReconciliationStatus == ReconciliationStatus.Uncleared
                    && l.Amount == amount
                )
                && e.Lines.Any(l => l.LoanPartId != null)
            )
            .Select(e => new
            {
                e.Id,
                e.Date,
                e.Description,
                Lines = e
                    .Lines.Select(l => new
                    {
                        l.Id,
                        l.AccountId,
                        l.Amount,
                        l.ReconciliationStatus,
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
            return [];

        var allAccountIds = candidates
            .SelectMany(c => c.Lines.Select(l => l.AccountId))
            .Distinct()
            .ToList();
        var accounts = await _dbContext
            .Accounts.AsNoTracking()
            .Where(a => allAccountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var matches = new List<CandidateMatch>();
        foreach (var candidate in candidates)
        {
            // Two lines that could both match is the same ambiguity Attach validation refuses,
            // so the entry is no candidate either (and SingleOrDefault would throw on it).
            var bankSideLines = candidate
                .Lines.Where(l =>
                    l.AccountId == bankSideAccountId
                    && l.ReconciliationStatus == ReconciliationStatus.Uncleared
                    && l.Amount == amount
                )
                .ToList();
            if (bankSideLines.Count != 1)
                continue;
            var l1 = bankSideLines[0];
            if (!accounts.TryGetValue(l1.AccountId, out var l1Account))
                continue;
            if (l1Account.CurrencyCode.Value != currency)
                continue;

            // The counter-side name for the hint: the loan interest/principal line (attributed)
            // best names the payment; fall back to any other line.
            var counterLine = candidate.Lines.FirstOrDefault(l =>
                l.Id != l1.Id && accounts.ContainsKey(l.AccountId)
            ) ?? candidate.Lines.FirstOrDefault(l => l.Id != l1.Id);
            if (counterLine is null)
                continue;

            matches.Add(
                new CandidateMatch(
                    candidate.Id,
                    candidate.Date,
                    candidate.Description,
                    counterLine.AccountId,
                    accounts.TryGetValue(counterLine.AccountId, out var ca)
                        ? ca.Name
                        : string.Empty,
                    counterLine.Amount
                )
            );
        }
        return matches;
    }

    /// <summary>
    /// Common intermediate produced by <see cref="FindSelfTransferCandidatesAsync"/>; carries every
    /// field both the hint and the picker outputs need (the picker also surfaces the counter amount).
    /// </summary>
    private sealed record CandidateMatch(
        JournalEntryId Id,
        DateOnly Date,
        string? Description,
        AccountId OtherAccountId,
        string OtherAccountName,
        long CounterAmount
    );
}
