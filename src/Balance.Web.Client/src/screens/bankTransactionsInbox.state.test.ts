import { describe, expect, it, vi } from 'vitest';
import type { Account } from '../api/accounts';
import type { BankAccount } from '../api/bankAccounts';
import type { BankTransaction } from '../api/bankTransactions';
import {
    asAccountId,
    asBankAccountId,
    asBankTransactionId,
    asCounterpartyId,
    asJournalEntryId,
    type AccountId,
    type BankTransactionId,
    type CounterpartyId,
} from '../lib/domain';
import {
    applyBulkPatchToOverride,
    attachableRows,
    buildRowRequest,
    buildSuggestionOverride,
    findDeferredSiblings,
    releaseDeferrals,
    collectNewCounterpartyNames,
    distinctRowCurrencies,
    emptyDraft,
    isPristine,
    pickSuggestedAccountId,
    removeKeysFor,
    rowStatus,
    runAttachMatches,
    runSaveAll,
    setBulkDismissDrafts,
    type RowDraft,
    type SaveAllRow,
    type SaveAllAction,
} from './bankTransactionsInbox.state';
import type { SuggestedCounterAccount } from '../api/counterparties';

const cpA = asCounterpartyId('11111111-1111-1111-1111-111111111111');
const cpB = asCounterpartyId('22222222-2222-2222-2222-222222222222');
const cpC = asCounterpartyId('33333333-3333-3333-3333-333333333333');

const accGroceries = asAccountId('a1111111-1111-1111-1111-111111111111');
const accCurrent = asAccountId('a2222222-2222-2222-2222-222222222222');
const accSavings = asAccountId('a3333333-3333-3333-3333-333333333333');
const accUsdInbox = asAccountId('a4444444-4444-4444-4444-444444444444');

const baCurrent = asBankAccountId('b1111111-1111-1111-1111-111111111111');
const baExternal = asBankAccountId('b2222222-2222-2222-2222-222222222222');

function bt(overrides: Partial<BankTransaction> = {}): BankTransaction {
    return {
        id: asBankTransactionId('bt000001-0000-0000-0000-000000000000'),
        bankAccountId: baCurrent,
        bookingDate: '2026-05-20',
        money: { amount: -4200, currencyCode: 'EUR' },
        description: 'AH groceries',
        counterpartyName: 'AH',
        counterpartyAccountNumber: 'NL00BANK1234567890',
        valueDate: null,
        reference: null,
        mandateId: null,
        sepaCreditorId: null,
        foreignAmount: null,
        foreignCurrencyCode: null,
        exchangeRate: null,
        importerKey: null,
        journalEntryId: null,
        dismissedAt: null,
        dismissedReason: null,
        matchingJournalEntry: null,
        loanPaymentHint: null,
        counterSideBankAccount: null,
        ...overrides,
    };
}

function account(id: AccountId, overrides: Partial<Account> = {}): Account {
    return {
        id,
        name: 'Account',
        code: '5000',
        type: 'Expense',
        currencyCode: 'EUR',
        isPostable: true,
        isLiquid: true,
        horizon: 'ShortTerm',
        parentId: null,
        icon: null,
        balance: { amount: 0, currencyCode: 'EUR' },
        bankAccount: null,
        ...overrides,
    };
}

/** Vitest's `toBeNull` doesn't narrow — this guard does, so the rest of the
 *  test reads `req.x` instead of `req!.x` and stays inside the no-non-null
 *  assertion lint rule. */
function expectNotNull<T>(value: T | null): T {
    expect(value).not.toBeNull();
    if (value === null) throw new Error('expected non-null value');
    return value;
}

describe('rowStatus', () => {
    it('returns empty when nothing is set', () => {
        expect(rowStatus(emptyDraft())).toBe('empty');
    });

    it('returns deferred for a row whose sibling leg will create the entry', () => {
        expect(rowStatus(emptyDraft(), true)).toBe('deferred');
    });

    it('returns ready when an existing counterparty and account are set', () => {
        expect(
            rowStatus({
                counterpartyMode: 'existing',
                counterpartyId: cpA,
                newCounterpartyName: '',
                accountId: accGroceries,
            }),
        ).toBe('ready');
    });

    it('returns ready for a self-transfer (existing mode, null cp, account set)', () => {
        expect(
            rowStatus({
                counterpartyMode: 'existing',
                counterpartyId: null,
                newCounterpartyName: '',
                accountId: accSavings,
            }),
        ).toBe('ready');
    });

    it('returns ready for a new-counterparty row with an account', () => {
        expect(
            rowStatus({
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'New Vendor',
                accountId: accGroceries,
            }),
        ).toBe('ready');
    });

    it('returns invalid when the counterparty side is set but no account', () => {
        expect(
            rowStatus({
                counterpartyMode: 'existing',
                counterpartyId: cpA,
                newCounterpartyName: '',
                accountId: null,
            }),
        ).toBe('invalid');
    });

    it('returns invalid when an account is set but new-counterparty name is blank', () => {
        expect(
            rowStatus({
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: '   ',
                accountId: accGroceries,
            }),
        ).toBe('invalid');
    });
});

describe('pickSuggestedAccountId', () => {
    it('returns the first suggestion that matches currency and is not the BT bank-side account', () => {
        const accountsById = new Map<AccountId, Account>([
            [accCurrent, account(accCurrent, { currencyCode: 'EUR' })],
            [accGroceries, account(accGroceries, { currencyCode: 'EUR' })],
            [accUsdInbox, account(accUsdInbox, { currencyCode: 'USD' })],
        ]);
        const id = pickSuggestedAccountId(
            [
                { accountId: accCurrent, amount: -4200 },
                { accountId: accUsdInbox, amount: -4200 },
                { accountId: accGroceries, amount: -4200 },
            ],
            accountsById,
            'EUR',
            accCurrent,
        );
        expect(id).toBe(accGroceries);
    });

    it('returns null when no suggestion matches', () => {
        expect(pickSuggestedAccountId([], new Map(), 'EUR', null)).toBeNull();
    });
});

describe('collectNewCounterpartyNames', () => {
    it('returns each distinct (case-insensitive) name once, ignoring blank rows and existing-mode rows', () => {
        const drafts: RowDraft[] = [
            { ...emptyDraft(), counterpartyMode: 'new', newCounterpartyName: 'Acme Co' },
            { ...emptyDraft(), counterpartyMode: 'new', newCounterpartyName: 'ACME CO' },
            { ...emptyDraft(), counterpartyMode: 'new', newCounterpartyName: '   ' },
            { ...emptyDraft(), counterpartyMode: 'new', newCounterpartyName: 'Beta' },
            {
                ...emptyDraft(),
                counterpartyMode: 'existing',
                counterpartyId: cpA,
                newCounterpartyName: 'Ignored',
            },
        ];
        expect(collectNewCounterpartyNames(drafts)).toEqual(['Acme Co', 'Beta']);
    });
});

describe('buildSuggestionOverride', () => {
    const externalBankAccount: BankAccount = {
        id: baExternal,
        type: 'Current',
        iban: 'NL00BANK1234567890',
        accountNumber: null,
        cardIdentifier: null,
        fundingBankAccountId: null,
        bic: null,
        bankName: null,
        accountHolderName: null,
        currencyCode: 'EUR',
        importerKey: null,
        accountId: null,
        counterpartyId: cpB,
    };

    it('returns null when neither IBAN matches a CP nor a suggestion is available', () => {
        const patch = buildSuggestionOverride(bt(), [], new Map(), new Map(), null);
        expect(patch).toBeNull();
    });

    it('produces a CP-only patch when the IBAN matches but no account suggestion exists', () => {
        const patch = buildSuggestionOverride(
            bt(),
            [externalBankAccount],
            new Map(),
            new Map(),
            null,
        );
        expect(patch).toEqual({
            counterpartyMode: 'existing',
            counterpartyId: cpB,
            newCounterpartyName: '',
        });
    });

    it('combines the IBAN-matched CP with the picked last-used account', () => {
        const suggestions = new Map<CounterpartyId, readonly SuggestedCounterAccount[]>([
            [cpB, [{ accountId: accGroceries, amount: -100 }]],
        ]);
        const accountsById = new Map<AccountId, Account>([[accGroceries, account(accGroceries)]]);
        const patch = buildSuggestionOverride(
            bt(),
            [externalBankAccount],
            suggestions,
            accountsById,
            null,
        );
        expect(patch).toEqual({
            counterpartyMode: 'existing',
            counterpartyId: cpB,
            newCounterpartyName: '',
            accountId: accGroceries,
        });
    });

    const ownSavingsBankAccount: BankAccount = {
        ...externalBankAccount,
        type: 'Savings',
        iban: 'NL00BANK1234567890',
        accountId: accSavings,
        counterpartyId: null,
    };

    it('fills a self-transfer when the IBAN belongs to one of your own bank accounts', () => {
        const accountsById = new Map<AccountId, Account>([
            [accSavings, account(accSavings, { type: 'Asset' })],
        ]);
        const patch = buildSuggestionOverride(
            bt({ counterpartyAccountNumber: 'nl00 bank 1234 5678 90' }),
            [ownSavingsBankAccount],
            new Map(),
            accountsById,
            accCurrent,
        );
        expect(patch).toEqual({
            counterpartyMode: 'existing',
            counterpartyId: null,
            newCounterpartyName: '',
            accountId: accSavings,
        });
    });

    it('prefers the self-transfer over a counterparty sharing the same IBAN', () => {
        const accountsById = new Map<AccountId, Account>([[accSavings, account(accSavings)]]);
        const patch = buildSuggestionOverride(
            bt(),
            [externalBankAccount, ownSavingsBankAccount],
            new Map(),
            accountsById,
            accCurrent,
        );
        expect(patch?.accountId).toBe(accSavings);
        expect(patch?.counterpartyId).toBeNull();
    });

    it("skips a self-transfer onto the row's own bank-side account", () => {
        const accountsById = new Map<AccountId, Account>([[accSavings, account(accSavings)]]);
        const patch = buildSuggestionOverride(
            bt(),
            [ownSavingsBankAccount],
            new Map(),
            accountsById,
            accSavings,
        );
        expect(patch).toBeNull();
    });

    it('skips a self-transfer whose own account uses another currency', () => {
        const accountsById = new Map<AccountId, Account>([
            [accSavings, account(accSavings, { currencyCode: 'USD' })],
        ]);
        const patch = buildSuggestionOverride(
            bt(),
            [ownSavingsBankAccount],
            new Map(),
            accountsById,
            accCurrent,
        );
        expect(patch).toBeNull();
    });

    it('skips a row that already matches a journal entry, so Save cannot duplicate it', () => {
        const accountsById = new Map<AccountId, Account>([[accSavings, account(accSavings)]]);
        const patch = buildSuggestionOverride(
            bt({
                matchingJournalEntry: {
                    id: asJournalEntryId('e0000001-0000-0000-0000-000000000000'),
                    date: '2026-05-20',
                    description: null,
                    otherAccountId: accSavings,
                    otherAccountName: 'Savings',
                },
            }),
            [ownSavingsBankAccount],
            new Map(),
            accountsById,
            accCurrent,
        );
        expect(patch).toBeNull();
    });
});

describe('findDeferredSiblings', () => {
    const baSavings = asBankAccountId('b3333333-3333-3333-3333-333333333333');
    const ibanCurrent = 'NL00BANK1111111111';
    const ibanSavings = 'NL00BANK2222222222';

    const ownCurrent: BankAccount = {
        id: baCurrent,
        type: 'Current',
        iban: ibanCurrent,
        accountNumber: null,
        cardIdentifier: null,
        fundingBankAccountId: null,
        bic: null,
        bankName: null,
        accountHolderName: null,
        currencyCode: 'EUR',
        importerKey: null,
        accountId: accCurrent,
        counterpartyId: null,
    };
    const ownSavings: BankAccount = {
        ...ownCurrent,
        id: baSavings,
        type: 'Savings',
        iban: ibanSavings,
        accountId: accSavings,
    };
    const bankAccounts = [ownCurrent, ownSavings];

    const outgoing = bt({
        id: asBankTransactionId('bt000001-0000-0000-0000-000000000000'),
        bankAccountId: baCurrent,
        bookingDate: '2026-05-20',
        money: { amount: -25_000, currencyCode: 'EUR' },
        counterpartyAccountNumber: ibanSavings,
    });
    const incoming = bt({
        id: asBankTransactionId('bt000002-0000-0000-0000-000000000000'),
        bankAccountId: baSavings,
        bookingDate: '2026-05-21',
        money: { amount: 25_000, currencyCode: 'EUR' },
        counterpartyAccountNumber: ibanCurrent,
    });

    it('defers the later leg, pointing at the leg that will create the entry', () => {
        expect([...findDeferredSiblings([outgoing, incoming], bankAccounts)]).toEqual([
            [incoming.id, outgoing.id],
        ]);
    });

    it('defers the later leg regardless of list order', () => {
        expect([...findDeferredSiblings([incoming, outgoing], bankAccounts)]).toEqual([
            [incoming.id, outgoing.id],
        ]);
    });

    it('defers nothing when only one leg is in the batch', () => {
        expect(findDeferredSiblings([outgoing], bankAccounts).size).toBe(0);
    });

    it('defers nothing outside the attach date window', () => {
        const late = { ...incoming, bookingDate: '2026-05-30' };
        expect(findDeferredSiblings([outgoing, late], bankAccounts).size).toBe(0);
    });

    it('defers nothing when the amounts are not equal and opposite', () => {
        const other = { ...incoming, money: { amount: 25_001, currencyCode: 'EUR' } };
        expect(findDeferredSiblings([outgoing, other], bankAccounts).size).toBe(0);
    });

    it('defers nothing when the rows do not point at each other', () => {
        const elsewhere = { ...incoming, counterpartyAccountNumber: 'NL00BANK9999999999' };
        expect(findDeferredSiblings([outgoing, elsewhere], bankAccounts).size).toBe(0);
    });

    it('pairs each leg once, leaving a third unmatched row alone', () => {
        const third = {
            ...incoming,
            id: asBankTransactionId('bt000003-0000-0000-0000-000000000000'),
            bookingDate: '2026-05-22',
        };
        const deferred = findDeferredSiblings([outgoing, incoming, third], bankAccounts);
        expect([...deferred.keys()]).toEqual([incoming.id]);
    });
});

describe('releaseDeferrals', () => {
    const generator = asBankTransactionId('bt000001-0000-0000-0000-000000000000');
    const sibling = asBankTransactionId('bt000002-0000-0000-0000-000000000000');
    const unrelated = asBankTransactionId('bt000003-0000-0000-0000-000000000000');
    const deferredBy = new Map([[sibling, generator]]);

    it('releases a deferral when its own row is touched', () => {
        expect(releaseDeferrals(deferredBy, [sibling]).size).toBe(0);
    });

    it('releases a deferral when the row that would create the entry is touched', () => {
        expect(releaseDeferrals(deferredBy, [generator]).size).toBe(0);
    });

    it('keeps deferrals that neither end of the pair is involved in', () => {
        expect(releaseDeferrals(deferredBy, [unrelated])).toBe(deferredBy);
    });
});

describe('isPristine', () => {
    it('matches identical drafts', () => {
        const a = emptyDraft();
        expect(isPristine(a, a)).toBe(true);
    });

    it('flags account changes', () => {
        const prefill = emptyDraft();
        expect(isPristine({ ...prefill, accountId: accGroceries }, prefill)).toBe(false);
    });
});

describe('buildRowRequest', () => {
    it('projects a ready row to a single-line categorize request with the inverse sign', () => {
        const row = bt({ money: { amount: -4200, currencyCode: 'EUR' } });
        const draft: RowDraft = {
            counterpartyMode: 'existing',
            counterpartyId: cpA,
            newCounterpartyName: '',
            accountId: accGroceries,
        };
        const req = expectNotNull(buildRowRequest(row, draft, new Map()));
        expect(req.counterpartyId).toBe(cpA);
        expect(req.newCounterparty).toBeNull();
        expect(req.date).toBe('2026-05-20');
        expect(req.description).toBe('AH groceries');
        expect(req.lines).toHaveLength(1);
        expect(req.lines[0]).toEqual({ accountId: accGroceries, amount: 4200, description: null });
    });

    it('uses a negative line amount for an incoming BT', () => {
        const row = bt({ money: { amount: 25_000, currencyCode: 'EUR' } });
        const draft: RowDraft = {
            counterpartyMode: 'existing',
            counterpartyId: cpA,
            newCounterpartyName: '',
            accountId: accGroceries,
        };
        const req = expectNotNull(buildRowRequest(row, draft, new Map()));
        expect(req.lines[0]?.amount).toBe(-25_000);
    });

    it('emits a null counterpartyId for a self-transfer', () => {
        const draft: RowDraft = {
            counterpartyMode: 'existing',
            counterpartyId: null,
            newCounterpartyName: '',
            accountId: accSavings,
        };
        const req = expectNotNull(buildRowRequest(bt(), draft, new Map()));
        expect(req.counterpartyId).toBeNull();
    });

    it('rewrites a new-CP row to its preflight-created counterpartyId', () => {
        const draft: RowDraft = {
            counterpartyMode: 'new',
            counterpartyId: null,
            newCounterpartyName: 'Acme Co',
            accountId: accGroceries,
        };
        const created = new Map<string, CounterpartyId>([['acme co', cpC]]);
        const req = expectNotNull(buildRowRequest(bt(), draft, created));
        expect(req.counterpartyId).toBe(cpC);
        expect(req.newCounterparty).toBeNull();
    });

    it('returns null for a not-ready row', () => {
        const draft: RowDraft = {
            counterpartyMode: 'existing',
            counterpartyId: cpA,
            newCounterpartyName: '',
            accountId: null,
        };
        expect(buildRowRequest(bt(), draft, new Map())).toBeNull();
    });
});

describe('runSaveAll', () => {
    function categorizeAction(draft: Partial<RowDraft> = {}): SaveAllAction {
        return {
            kind: 'categorize',
            draft: {
                counterpartyMode: 'existing',
                counterpartyId: cpA,
                newCounterpartyName: '',
                accountId: accGroceries,
                ...draft,
            },
        };
    }

    function dismissAction(reason: string): SaveAllAction {
        return { kind: 'dismiss', reason };
    }

    function readyRow(
        id: string,
        draft: Partial<RowDraft> = {},
        btOverride: Partial<BankTransaction> = {},
    ): SaveAllRow {
        return {
            id: asBankTransactionId(id),
            bt: bt(btOverride),
            action: categorizeAction(draft),
        };
    }

    function dismissRow(
        id: string,
        reason: string,
        btOverride: Partial<BankTransaction> = {},
    ): SaveAllRow {
        return {
            id: asBankTransactionId(id),
            bt: bt(btOverride),
            action: dismissAction(reason),
        };
    }

    it('runs categorize sequentially in row order', async () => {
        const order: BankTransactionId[] = [];
        let inFlight = 0;
        let maxInFlight = 0;
        const categorize = vi.fn(async (id: BankTransactionId) => {
            inFlight += 1;
            maxInFlight = Math.max(maxInFlight, inFlight);
            await Promise.resolve();
            order.push(id);
            inFlight -= 1;
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000001'),
            readyRow('bt000001-0000-0000-0000-000000000002'),
            readyRow('bt000001-0000-0000-0000-000000000003'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            dismiss: vi.fn(),
        });
        expect(summary).toEqual({ categorized: 3, dismissed: 0, failed: 0 });
        expect(order).toEqual(rows.map(r => r.id));
        expect(maxInFlight).toBe(1);
    });

    it('preflights each distinct new counterparty name once, before any categorize call', async () => {
        const events: string[] = [];
        const createCounterparty = vi.fn((name: string) => {
            events.push(`create:${name}`);
            return Promise.resolve(name === 'Acme Co' ? cpB : cpC);
        });
        const categorize = vi.fn((id: BankTransactionId) => {
            events.push(`categorize:${id}`);
            return Promise.resolve();
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-00000000000a', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'Acme Co',
            }),
            readyRow('bt000001-0000-0000-0000-00000000000b', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'ACME CO',
            }),
            readyRow('bt000001-0000-0000-0000-00000000000c', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'Beta',
            }),
        ];

        const summary = await runSaveAll(rows, {
            createCounterparty,
            categorize,
            dismiss: vi.fn(),
        });

        expect(summary.categorized).toBe(3);
        expect(createCounterparty).toHaveBeenCalledTimes(2);
        expect(createCounterparty).toHaveBeenNthCalledWith(1, 'Acme Co');
        expect(createCounterparty).toHaveBeenNthCalledWith(2, 'Beta');
        // every create happens before any categorize
        const firstCategorize = events.findIndex(e => e.startsWith('categorize:'));
        const lastCreate = events.findLastIndex(e => e.startsWith('create:'));
        expect(firstCategorize).toBeGreaterThan(lastCreate);
    });

    it('continues past a failed categorize (best-effort, no abort) and reports the failure per row', async () => {
        const outcomes: { id: BankTransactionId; ok: boolean; error?: string }[] = [];
        let call = 0;
        const categorize = vi.fn(() => {
            call += 1;
            if (call === 2) return Promise.reject(new Error('boom'));
            return Promise.resolve();
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000011'),
            readyRow('bt000001-0000-0000-0000-000000000012'),
            readyRow('bt000001-0000-0000-0000-000000000013'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            dismiss: vi.fn(),
            onRowResult: (id, outcome) =>
                outcomes.push(
                    outcome.ok ? { id, ok: true } : { id, ok: false, error: outcome.error },
                ),
        });
        expect(summary).toEqual({ categorized: 2, dismissed: 0, failed: 1 });
        expect(categorize).toHaveBeenCalledTimes(3);
        expect(outcomes).toEqual([
            { id: rows[0]?.id, ok: true },
            { id: rows[1]?.id, ok: false, error: 'boom' },
            { id: rows[2]?.id, ok: true },
        ]);
    });

    it('fails every row whose new-CP creation failed, but still saves the others', async () => {
        const createCounterparty = vi.fn((name: string) => {
            if (name === 'Bad') return Promise.reject(new Error('cp boom'));
            return Promise.resolve(cpB);
        });
        const categorize = vi.fn(() => Promise.resolve());
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000021', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'Bad',
            }),
            readyRow('bt000001-0000-0000-0000-000000000022', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'BAD',
            }),
            readyRow('bt000001-0000-0000-0000-000000000023', {
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: 'Good',
            }),
        ];
        const failures: { id: BankTransactionId; error: string }[] = [];
        const summary = await runSaveAll(rows, {
            createCounterparty,
            categorize,
            dismiss: vi.fn(),
            onRowResult: (id, outcome) => {
                if (!outcome.ok) failures.push({ id, error: outcome.error });
            },
        });
        expect(summary).toEqual({ categorized: 1, dismissed: 0, failed: 2 });
        expect(categorize).toHaveBeenCalledTimes(1);
        expect(failures.map(f => f.id)).toEqual([rows[0]?.id, rows[1]?.id]);
    });

    it('emits onProgress with monotonically increasing done counts', async () => {
        const progress: [number, number][] = [];
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000031'),
            readyRow('bt000001-0000-0000-0000-000000000032'),
        ];
        await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize: vi.fn(() => Promise.resolve()),
            dismiss: vi.fn(),
            onProgress: (done, total) => progress.push([done, total]),
        });
        expect(progress).toEqual([
            [0, 2],
            [1, 2],
            [2, 2],
        ]);
    });

    it('routes dismiss-action rows to deps.dismiss with the row reason', async () => {
        const dismiss = vi.fn(() => Promise.resolve());
        const categorize = vi.fn(() => Promise.resolve());
        const rows = [
            dismissRow('bt000001-0000-0000-0000-000000000041', 'fee correction'),
            dismissRow('bt000001-0000-0000-0000-000000000042', 'test transaction'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            dismiss,
        });
        expect(summary).toEqual({ categorized: 0, dismissed: 2, failed: 0 });
        expect(categorize).not.toHaveBeenCalled();
        expect(dismiss).toHaveBeenNthCalledWith(1, rows[0]?.id, 'fee correction');
        expect(dismiss).toHaveBeenNthCalledWith(2, rows[1]?.id, 'test transaction');
    });

    it('mixes categorize and dismiss actions sequentially in row order', async () => {
        const events: string[] = [];
        const categorize = vi.fn((id: BankTransactionId) => {
            events.push(`categorize:${id}`);
            return Promise.resolve();
        });
        const dismiss = vi.fn((id: BankTransactionId, reason: string) => {
            events.push(`dismiss:${id}:${reason}`);
            return Promise.resolve();
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000051'),
            dismissRow('bt000001-0000-0000-0000-000000000052', 'self-transfer sibling'),
            readyRow('bt000001-0000-0000-0000-000000000053'),
            dismissRow('bt000001-0000-0000-0000-000000000054', 'self-transfer sibling'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            dismiss,
        });
        expect(summary).toEqual({ categorized: 2, dismissed: 2, failed: 0 });
        expect(events).toEqual([
            `categorize:${rows[0]?.id ?? ''}`,
            `dismiss:${rows[1]?.id ?? ''}:self-transfer sibling`,
            `categorize:${rows[2]?.id ?? ''}`,
            `dismiss:${rows[3]?.id ?? ''}:self-transfer sibling`,
        ]);
    });

    it('continues past a failed dismiss and reports the failure per row', async () => {
        const outcomes: { id: BankTransactionId; ok: boolean; error?: string }[] = [];
        let call = 0;
        const dismiss = vi.fn(() => {
            call += 1;
            if (call === 1) return Promise.reject(new Error('dismiss boom'));
            return Promise.resolve();
        });
        const rows = [
            dismissRow('bt000001-0000-0000-0000-000000000061', 'reason A'),
            dismissRow('bt000001-0000-0000-0000-000000000062', 'reason B'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize: vi.fn(),
            dismiss,
            onRowResult: (id, outcome) =>
                outcomes.push(
                    outcome.ok ? { id, ok: true } : { id, ok: false, error: outcome.error },
                ),
        });
        expect(summary).toEqual({ categorized: 0, dismissed: 1, failed: 1 });
        expect(dismiss).toHaveBeenCalledTimes(2);
        expect(outcomes).toEqual([
            { id: rows[0]?.id, ok: false, error: 'dismiss boom' },
            { id: rows[1]?.id, ok: true },
        ]);
    });

    it('does not preflight new counterparties for dismiss-only rows', async () => {
        const createCounterparty = vi.fn(() => Promise.resolve(cpB));
        const rows = [
            dismissRow('bt000001-0000-0000-0000-000000000071', 'reason'),
            dismissRow('bt000001-0000-0000-0000-000000000072', 'reason'),
        ];
        await runSaveAll(rows, {
            createCounterparty,
            categorize: vi.fn(),
            dismiss: vi.fn(() => Promise.resolve()),
        });
        expect(createCounterparty).not.toHaveBeenCalled();
    });
});

// ─────────────────────────────────────────────────────────────────────────────
// Multi-select + bulk-apply (issue #85)
// ─────────────────────────────────────────────────────────────────────────────

const id1 = asBankTransactionId('bt000001-0000-0000-0000-000000000101');
const id2 = asBankTransactionId('bt000001-0000-0000-0000-000000000102');
const id3 = asBankTransactionId('bt000001-0000-0000-0000-000000000103');
const id5 = asBankTransactionId('bt000001-0000-0000-0000-000000000105');

describe('distinctRowCurrencies', () => {
    function row(currency: string) {
        return { money: { currencyCode: currency } };
    }

    it('returns the distinct currency set in first-seen order', () => {
        const cs = distinctRowCurrencies([row('EUR'), row('EUR'), row('USD'), row('GBP')]);
        expect(cs).toEqual(['EUR', 'USD', 'GBP']);
    });

    it('returns an empty list for no rows', () => {
        expect(distinctRowCurrencies([])).toEqual([]);
    });
});

describe('applyBulkPatchToOverride', () => {
    it('writes both fields when both pickers are filled, overwriting prior edits', () => {
        const prior: Partial<RowDraft> = {
            counterpartyMode: 'existing',
            counterpartyId: cpA,
            accountId: accCurrent,
        };
        const out = applyBulkPatchToOverride(prior, {
            counterparty: { kind: 'existing', counterpartyId: cpB },
            accountId: accGroceries,
        });
        expect(out).toEqual({
            counterpartyMode: 'existing',
            counterpartyId: cpB,
            newCounterpartyName: '',
            accountId: accGroceries,
        });
    });

    it('leaves the account untouched when only Counterparty is supplied', () => {
        const prior: Partial<RowDraft> = { accountId: accCurrent };
        const out = applyBulkPatchToOverride(prior, {
            counterparty: { kind: 'existing', counterpartyId: cpA },
            accountId: null,
        });
        expect(out.accountId).toBe(accCurrent);
        expect(out.counterpartyMode).toBe('existing');
        expect(out.counterpartyId).toBe(cpA);
    });

    it('leaves the counterparty untouched when only Account is supplied', () => {
        const prior: Partial<RowDraft> = {
            counterpartyMode: 'existing',
            counterpartyId: cpA,
        };
        const out = applyBulkPatchToOverride(prior, {
            counterparty: null,
            accountId: accGroceries,
        });
        expect(out.counterpartyMode).toBe('existing');
        expect(out.counterpartyId).toBe(cpA);
        expect(out.accountId).toBe(accGroceries);
    });

    it('applies a self-transfer (existing mode, null cpId) when the picker says so', () => {
        const out = applyBulkPatchToOverride(undefined, {
            counterparty: { kind: 'existing', counterpartyId: null },
            accountId: accSavings,
        });
        expect(out.counterpartyMode).toBe('existing');
        expect(out.counterpartyId).toBeNull();
        expect(out.newCounterpartyName).toBe('');
        expect(out.accountId).toBe(accSavings);
    });

    it("applies a 'new' counterparty by name", () => {
        const out = applyBulkPatchToOverride(undefined, {
            counterparty: { kind: 'new', name: 'Acme Co' },
            accountId: null,
        });
        expect(out.counterpartyMode).toBe('new');
        expect(out.counterpartyId).toBeNull();
        expect(out.newCounterpartyName).toBe('Acme Co');
    });

    it('returns a fresh override (does not mutate the input)', () => {
        const prior: Partial<RowDraft> = { accountId: accCurrent };
        const out = applyBulkPatchToOverride(prior, {
            counterparty: null,
            accountId: accGroceries,
        });
        expect(out).not.toBe(prior);
        expect(prior.accountId).toBe(accCurrent);
    });
});

// ─────────────────────────────────────────────────────────────────────────────
// Bulk dismiss-draft helpers (issue #86)
// ─────────────────────────────────────────────────────────────────────────────

describe('setBulkDismissDrafts', () => {
    it('stages the same reason on every id', () => {
        const next = setBulkDismissDrafts(new Map(), [id1, id2, id3], 'fee correction');
        expect(next.get(id1)).toBe('fee correction');
        expect(next.get(id2)).toBe('fee correction');
        expect(next.get(id3)).toBe('fee correction');
    });

    it('overwrites an existing reason for an id', () => {
        const start = new Map<BankTransactionId, string>([[id1, 'old']]);
        const next = setBulkDismissDrafts(start, [id1], 'new');
        expect(next.get(id1)).toBe('new');
    });

    it('preserves entries outside the id list', () => {
        const start = new Map<BankTransactionId, string>([[id5, 'kept']]);
        const next = setBulkDismissDrafts(start, [id1], 'new');
        expect(next.get(id5)).toBe('kept');
        expect(next.get(id1)).toBe('new');
    });

    it('does not mutate the input map', () => {
        const start = new Map<BankTransactionId, string>();
        const next = setBulkDismissDrafts(start, [id1], 'r');
        expect(start.has(id1)).toBe(false);
        expect(next).not.toBe(start);
    });
});

describe('removeKeysFor', () => {
    it('drops entries that match', () => {
        const start = new Map<BankTransactionId, string>([
            [id1, 'a'],
            [id2, 'b'],
        ]);
        const next = removeKeysFor(start, [id1]);
        expect(next.has(id1)).toBe(false);
        expect(next.get(id2)).toBe('b');
    });

    it('returns the same instance when no key matched (idempotent)', () => {
        const start = new Map<BankTransactionId, string>([[id1, 'a']]);
        const next = removeKeysFor(start, [id2, id3]);
        expect(next).toBe(start);
    });

    it('handles a Set of keys', () => {
        const start = new Map<BankTransactionId, string>([
            [id1, 'a'],
            [id2, 'b'],
        ]);
        const next = removeKeysFor(start, new Set([id1, id2]));
        expect(next.size).toBe(0);
    });
});

describe('bulk dismiss-draft mutual exclusion', () => {
    // Compose the three helpers the React component composes when the user
    // confirms a bulk-dismiss modal: write the reason to dismissDrafts and
    // clear the same ids from userOverrides + rowErrors.
    it('staging a dismiss reason and clearing categorize overrides+errors for those ids', () => {
        const overrides = new Map<BankTransactionId, Partial<RowDraft>>([
            [id1, { counterpartyMode: 'existing', counterpartyId: cpA }],
            [id5, { counterpartyMode: 'existing', counterpartyId: cpB }],
        ]);
        const errors = new Map<BankTransactionId, string>([[id1, 'boom']]);
        const drafts = new Map<BankTransactionId, string>();

        const ids = [id1, id2];
        const reason = 'fee correction';
        const newDrafts = setBulkDismissDrafts(drafts, ids, reason);
        const newOverrides = removeKeysFor(overrides, ids);
        const newErrors = removeKeysFor(errors, ids);

        // Reason carried per-row on every selected id.
        expect(newDrafts.get(id1)).toBe('fee correction');
        expect(newDrafts.get(id2)).toBe('fee correction');
        // Mutual exclusion: categorize overrides + errors cleared for those ids.
        expect(newOverrides.has(id1)).toBe(false);
        expect(newErrors.has(id1)).toBe(false);
        // Unrelated rows untouched.
        expect(newOverrides.get(id5)?.counterpartyId).toBe(cpB);
    });

    it('applying a categorize patch clears the dismiss draft on those ids', () => {
        const overrides = new Map<BankTransactionId, Partial<RowDraft>>();
        const drafts = new Map<BankTransactionId, string>([
            [id1, 'staged for dismiss'],
            [id5, 'unrelated stay'],
        ]);
        const ids = [id1, id2];

        const newOverride = applyBulkPatchToOverride(overrides.get(id1), {
            counterparty: { kind: 'existing', counterpartyId: cpA },
            accountId: null,
        });
        const newDrafts = removeKeysFor(drafts, ids);

        expect(newOverride.counterpartyId).toBe(cpA);
        // Mutual exclusion: dismiss-draft on id1 cleared.
        expect(newDrafts.has(id1)).toBe(false);
        // Other dismiss-drafts untouched.
        expect(newDrafts.get(id5)).toBe('unrelated stay');
    });
});

describe('attachableRows', () => {
    it('keeps only rows with an Attach hint, paired with the hinted entry', () => {
        const je = asJournalEntryId('e0000001-0000-0000-0000-000000000000');
        const hinted = bt({
            id: asBankTransactionId('bt000002-0000-0000-0000-000000000000'),
            matchingJournalEntry: {
                id: je,
                date: '2026-05-20',
                description: null,
                otherAccountId: accSavings,
                otherAccountName: 'Savings',
            },
        });
        expect(attachableRows([bt(), hinted])).toEqual([{ id: hinted.id, journalEntryId: je }]);
    });
});

describe('runAttachMatches', () => {
    const je = asJournalEntryId('e0000001-0000-0000-0000-000000000000');
    const id1 = asBankTransactionId('bt000001-0000-0000-0000-000000000000');
    const id2 = asBankTransactionId('bt000002-0000-0000-0000-000000000000');
    const id3 = asBankTransactionId('bt000003-0000-0000-0000-000000000000');

    it('attaches sequentially in row order', async () => {
        const order: string[] = [];
        let inFlight = 0;
        const attach = vi.fn(async (id: BankTransactionId) => {
            inFlight += 1;
            expect(inFlight).toBe(1);
            await Promise.resolve();
            order.push(id);
            inFlight -= 1;
        });
        const summary = await runAttachMatches(
            [
                { id: id1, journalEntryId: je },
                { id: id2, journalEntryId: je },
            ],
            { attach },
        );
        expect(order).toEqual([id1, id2]);
        expect(summary).toEqual({ attached: 2, failed: 0 });
    });

    it('continues past a failed attach and reports the failure per row', async () => {
        const results = new Map<BankTransactionId, unknown>();
        const attach = vi.fn((id: BankTransactionId) =>
            id === id2 ? Promise.reject(new Error('Already attached')) : Promise.resolve(),
        );
        const summary = await runAttachMatches(
            [
                { id: id1, journalEntryId: je },
                { id: id2, journalEntryId: je },
                { id: id3, journalEntryId: je },
            ],
            {
                attach,
                onRowResult: (id, outcome) => {
                    results.set(id, outcome);
                },
            },
        );
        expect(summary).toEqual({ attached: 2, failed: 1 });
        expect(results.get(id2)).toEqual({ ok: false, error: 'Already attached' });
        expect(results.get(id3)).toEqual({ ok: true });
    });

    it('reports progress per row', async () => {
        const seen: [number, number][] = [];
        await runAttachMatches(
            [
                { id: id1, journalEntryId: je },
                { id: id2, journalEntryId: je },
            ],
            {
                attach: () => Promise.resolve(),
                onProgress: (done, total) => {
                    seen.push([done, total]);
                },
            },
        );
        expect(seen).toEqual([
            [0, 2],
            [1, 2],
            [2, 2],
        ]);
    });
});
