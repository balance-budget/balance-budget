import { describe, expect, it, vi } from 'vitest';
import type { BankAccount } from '../api/bankAccounts';
import type { AttachMatch, BankTransaction, Suggestion } from '../api/bankTransactions';
import {
    asAccountId,
    asBankAccountId,
    asBankTransactionId,
    asCounterpartyId,
    asJournalEntryId,
    asLoanId,
    type BankTransactionId,
    type CounterpartyId,
} from '../lib/domain';
import {
    actionFor,
    applyBulkPatchToOverride,
    buildRowRequest,
    findDeferredSiblings,
    collectNewCounterpartyNames,
    distinctRowCurrencies,
    emptyDraft,
    isPristine,
    prefillFor,
    removeKeysFor,
    rowSlot,
    rowStatus,
    runSaveAll,
    setBulkDismissDrafts,
    skipsBulkApply,
    suggestedAccountPatch,
    withDeferredSiblings,
    type RowDraft,
    type SaveAllOutcome,
    type SaveAllRow,
    type SaveAllAction,
} from './bankTransactionsInbox.state';
import { aBankTransaction } from '../test-fixtures';

const cpA = asCounterpartyId('11111111-1111-1111-1111-111111111111');
const cpB = asCounterpartyId('22222222-2222-2222-2222-222222222222');
const cpC = asCounterpartyId('33333333-3333-3333-3333-333333333333');

const accGroceries = asAccountId('a1111111-1111-1111-1111-111111111111');
const accCurrent = asAccountId('a2222222-2222-2222-2222-222222222222');
const accSavings = asAccountId('a3333333-3333-3333-3333-333333333333');

const baCurrent = asBankAccountId('b1111111-1111-1111-1111-111111111111');

function bt(overrides: Partial<BankTransaction> = {}): BankTransaction {
    return aBankTransaction({
        id: 'bt000001-0000-0000-0000-000000000000',
        bankAccountId: baCurrent,
        bookingDate: '2026-05-20',
        money: { amount: -4200, currencyCode: 'EUR' },
        description: 'AH groceries',
        counterpartyName: 'AH',
        counterpartyAccountNumber: 'NL00BANK1234567890',
        importerKey: null,
        ...overrides,
    });
}

function suggestion(overrides: Partial<Suggestion> = {}): Suggestion {
    return {
        accounts: [{ accountId: accGroceries, confidence: 0.9 }],
        counterpartyId: cpB,
        newCounterpartyName: null,
        prefill: true,
        support: 12,
        isSelfTransfer: false,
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
                ...emptyDraft(),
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
                ...emptyDraft(),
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
                ...emptyDraft(),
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
                ...emptyDraft(),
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
                ...emptyDraft(),
                counterpartyMode: 'new',
                counterpartyId: null,
                newCounterpartyName: '   ',
                accountId: accGroceries,
            }),
        ).toBe('invalid');
    });
});

describe('suggestedAccountPatch', () => {
    it("adds the suggestion's Counterparty while the counterparty side is untouched", () => {
        expect(suggestedAccountPatch(emptyDraft(), suggestion(), accCurrent)).toEqual({
            accountId: accCurrent,
            counterpartyMode: 'existing',
            counterpartyId: cpB,
            newCounterpartyName: '',
        });
    });

    it('offers the new-Counterparty name when no existing Counterparty is known', () => {
        const patch = suggestedAccountPatch(
            emptyDraft(),
            suggestion({ counterpartyId: null, newCounterpartyName: 'Albert Heijn' }),
            accGroceries,
        );
        expect(patch).toEqual({
            accountId: accGroceries,
            counterpartyMode: 'new',
            counterpartyId: null,
            newCounterpartyName: 'Albert Heijn',
        });
    });

    it('keeps a Counterparty the user already picked', () => {
        const draft: RowDraft = { ...emptyDraft(), counterpartyId: cpA };
        expect(suggestedAccountPatch(draft, suggestion(), accGroceries)).toEqual({
            accountId: accGroceries,
        });
    });

    it('sets only the Account for a self-transfer', () => {
        const patch = suggestedAccountPatch(
            emptyDraft(),
            suggestion({ isSelfTransfer: true, counterpartyId: null }),
            accSavings,
        );
        expect(patch).toEqual({ accountId: accSavings });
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

describe('findDeferredSiblings', () => {
    const baSavings = asBankAccountId('b3333333-3333-3333-3333-333333333333');

    const ownCurrent: BankAccount = {
        id: baCurrent,
        type: 'Current',
        iban: 'NL00BANK1111111111',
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
        iban: null,
        accountNumber: 'D12345678',
        accountId: accSavings,
    };
    const bankAccounts = [ownCurrent, ownSavings];

    const outgoing = bt({
        id: asBankTransactionId('bt000001-0000-0000-0000-000000000000'),
        bankAccountId: baCurrent,
        bookingDate: '2026-05-20',
        money: { amount: -25_000, currencyCode: 'EUR' },
        counterpartyAccountNumber: 'D12345678',
        counterSideBankAccount: { id: baSavings, accountId: accSavings, counterpartyId: null },
    });
    const incoming = bt({
        id: asBankTransactionId('bt000002-0000-0000-0000-000000000000'),
        bankAccountId: baSavings,
        bookingDate: '2026-05-21',
        money: { amount: 25_000, currencyCode: 'EUR' },
        counterpartyAccountNumber: 'NL00BANK1111111111',
        counterSideBankAccount: { id: baCurrent, accountId: accCurrent, counterpartyId: null },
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
        const elsewhere = { ...incoming, counterSideBankAccount: null };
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

    it('attaches the later leg to the entry the earlier leg creates, after every other row', () => {
        const other = bt({ id: asBankTransactionId('bt000003-0000-0000-0000-000000000000') });
        const draft = { ...emptyDraft(), accountId: accSavings };
        const rows: SaveAllRow[] = [incoming, outgoing, other].map(row => ({
            id: row.id,
            bt: row,
            action: { kind: 'categorize', draft },
        }));
        const planned = withDeferredSiblings(rows, bankAccounts);
        expect(planned.map(r => r.id)).toEqual([outgoing.id, other.id, incoming.id]);
        expect(planned[2]?.action).toEqual({ kind: 'attachToCreated', generatorId: outgoing.id });
    });

    it('leaves a lone leg to categorize', () => {
        const rows: SaveAllRow[] = [
            { id: incoming.id, bt: incoming, action: { kind: 'categorize', draft: emptyDraft() } },
        ];
        expect(withDeferredSiblings(rows, bankAccounts)).toEqual(rows);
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
            ...emptyDraft(),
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
            ...emptyDraft(),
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
            ...emptyDraft(),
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
            ...emptyDraft(),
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
            ...emptyDraft(),
            counterpartyMode: 'existing',
            counterpartyId: cpA,
            newCounterpartyName: '',
            accountId: null,
        };
        expect(buildRowRequest(bt(), draft, new Map())).toBeNull();
    });
});

describe('runSaveAll', () => {
    const entryId = asJournalEntryId('e0000001-0000-0000-0000-0000000000aa');
    function categorizeAction(draft: Partial<RowDraft> = {}): SaveAllAction {
        return {
            kind: 'categorize',
            draft: {
                ...emptyDraft(),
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
            return entryId;
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000001'),
            readyRow('bt000001-0000-0000-0000-000000000002'),
            readyRow('bt000001-0000-0000-0000-000000000003'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            attach: vi.fn(),
            dismiss: vi.fn(),
        });
        expect(summary).toEqual({ categorized: 3, attached: 0, dismissed: 0, failed: 0 });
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
            return Promise.resolve(entryId);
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
            attach: vi.fn(),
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
            return Promise.resolve(entryId);
        });
        const rows = [
            readyRow('bt000001-0000-0000-0000-000000000011'),
            readyRow('bt000001-0000-0000-0000-000000000012'),
            readyRow('bt000001-0000-0000-0000-000000000013'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            attach: vi.fn(),
            dismiss: vi.fn(),
            onRowResult: (id, outcome) =>
                outcomes.push(
                    outcome.ok ? { id, ok: true } : { id, ok: false, error: outcome.error },
                ),
        });
        expect(summary).toEqual({ categorized: 2, attached: 0, dismissed: 0, failed: 1 });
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
        const categorize = vi.fn(() => Promise.resolve(entryId));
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
            attach: vi.fn(),
            dismiss: vi.fn(),
            onRowResult: (id, outcome) => {
                if (!outcome.ok) failures.push({ id, error: outcome.error });
            },
        });
        expect(summary).toEqual({ categorized: 1, attached: 0, dismissed: 0, failed: 2 });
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
            categorize: vi.fn(() => Promise.resolve(entryId)),
            attach: vi.fn(),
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
        const categorize = vi.fn(() => Promise.resolve(entryId));
        const rows = [
            dismissRow('bt000001-0000-0000-0000-000000000041', 'fee correction'),
            dismissRow('bt000001-0000-0000-0000-000000000042', 'test transaction'),
        ];
        const summary = await runSaveAll(rows, {
            createCounterparty: vi.fn(),
            categorize,
            attach: vi.fn(),
            dismiss,
        });
        expect(summary).toEqual({ categorized: 0, attached: 0, dismissed: 2, failed: 0 });
        expect(categorize).not.toHaveBeenCalled();
        expect(dismiss).toHaveBeenNthCalledWith(1, rows[0]?.id, 'fee correction');
        expect(dismiss).toHaveBeenNthCalledWith(2, rows[1]?.id, 'test transaction');
    });

    it('mixes categorize and dismiss actions sequentially in row order', async () => {
        const events: string[] = [];
        const categorize = vi.fn((id: BankTransactionId) => {
            events.push(`categorize:${id}`);
            return Promise.resolve(entryId);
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
            attach: vi.fn(),
            dismiss,
        });
        expect(summary).toEqual({ categorized: 2, attached: 0, dismissed: 2, failed: 0 });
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
            attach: vi.fn(),
            dismiss,
            onRowResult: (id, outcome) =>
                outcomes.push(
                    outcome.ok ? { id, ok: true } : { id, ok: false, error: outcome.error },
                ),
        });
        expect(summary).toEqual({ categorized: 0, attached: 0, dismissed: 1, failed: 1 });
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
            attach: vi.fn(),
            dismiss: vi.fn(() => Promise.resolve()),
        });
        expect(createCounterparty).not.toHaveBeenCalled();
    });
});

// ─────────────────────────────────────────────────────────────────────────────
// Multi-select + bulk-apply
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
            attachTo: null,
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
// Bulk dismiss-draft helpers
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

const matchA: AttachMatch = {
    id: asJournalEntryId('e0000001-0000-0000-0000-000000000001'),
    date: '2026-05-20',
    description: null,
    otherAccountId: accSavings,
    otherAccountName: 'Savings',
};
const matchB: AttachMatch = {
    ...matchA,
    id: asJournalEntryId('e0000001-0000-0000-0000-000000000002'),
    date: '2026-05-22',
};

describe('prefillFor', () => {
    it('pre-selects the Attach hint', () => {
        expect(prefillFor(bt({ attachMatches: [matchA], suggestion: suggestion() }))).toEqual({
            ...emptyDraft(),
            attachTo: matchA,
        });
    });

    it('leaves a row with several Attach matches empty, so the user picks one', () => {
        expect(
            prefillFor(bt({ attachMatches: [matchA, matchB], suggestion: suggestion() })),
        ).toEqual(emptyDraft());
    });

    it('fills the first Account and the Counterparty of a confident suggestion', () => {
        expect(prefillFor(bt({ suggestion: suggestion() }))).toEqual({
            ...emptyDraft(),
            counterpartyMode: 'existing',
            counterpartyId: cpB,
            newCounterpartyName: '',
            accountId: accGroceries,
        });
    });

    it('leaves the row empty when the suggestion is not confident', () => {
        expect(prefillFor(bt({ suggestion: suggestion({ prefill: false }) }))).toEqual(
            emptyDraft(),
        );
    });
});

describe('rowSlot', () => {
    const loanPaymentHint = {
        loanId: asLoanId('10000000-0000-0000-0000-000000000000'),
        loanName: 'Mortgage',
    };

    it('offers the Attach matches as chips', () => {
        expect(rowSlot(bt({ attachMatches: [matchA, matchB] }), emptyDraft(), false)).toBe(
            'matches',
        );
    });

    it('shows the pickers once the user opts out of the proposals', () => {
        const manual = { ...emptyDraft(), manual: true };
        expect(rowSlot(bt({ attachMatches: [matchA, matchB] }), manual, false)).toBe('categorize');
        expect(rowSlot(bt({ loanPaymentHint }), manual, false)).toBe('categorize');
        expect(rowSlot(bt({ suggestion: suggestion({ prefill: false }) }), manual, false)).toBe(
            'categorize',
        );
    });

    it('shows the entry to attach to as a line', () => {
        expect(rowSlot(bt(), { ...emptyDraft(), attachTo: matchA }, false)).toBe('attach');
    });

    it('ranks a deferred leg above a Loan payment hint', () => {
        expect(rowSlot(bt({ loanPaymentHint }), emptyDraft(), true)).toBe('deferred');
        expect(rowSlot(bt({ loanPaymentHint }), emptyDraft(), false)).toBe('loan');
    });

    it('offers candidate Accounts as chips until the row is filled in', () => {
        const row = bt({ suggestion: suggestion({ prefill: false }) });
        expect(rowSlot(row, emptyDraft(), false)).toBe('candidates');
        expect(rowSlot(row, { ...emptyDraft(), accountId: accGroceries }, false)).toBe(
            'categorize',
        );
    });

    it('shows the pickers otherwise', () => {
        expect(rowSlot(bt(), emptyDraft(), false)).toBe('categorize');
    });
});

describe('rowStatus with an entry to attach to', () => {
    it('is ready', () => {
        expect(rowStatus({ ...emptyDraft(), attachTo: matchA })).toBe('ready');
    });
});

describe('skipsBulkApply', () => {
    it('skips any row with Attach matches', () => {
        expect(skipsBulkApply(bt({ attachMatches: [matchA] }))).toBe(true);
        expect(skipsBulkApply(bt({ attachMatches: [matchA, matchB] }))).toBe(true);
        expect(skipsBulkApply(bt())).toBe(false);
    });
});

describe('applyBulkPatchToOverride with an entry to attach to', () => {
    it('drops the entry: the user said what the row is', () => {
        const out = applyBulkPatchToOverride(
            { attachTo: matchA },
            { counterparty: null, accountId: accGroceries },
        );
        expect(out.attachTo).toBeNull();
    });
});

describe('actionFor', () => {
    it('attaches when the draft names an entry', () => {
        expect(actionFor({ ...emptyDraft(), attachTo: matchA })).toEqual({
            kind: 'attach',
            journalEntryId: matchA.id,
        });
    });

    it('categorizes otherwise', () => {
        const draft = { ...emptyDraft(), accountId: accGroceries };
        expect(actionFor(draft)).toEqual({ kind: 'categorize', draft });
    });
});

describe('runSaveAll attach actions', () => {
    const first = asBankTransactionId('bt000001-0000-0000-0000-000000000201');
    const second = asBankTransactionId('bt000001-0000-0000-0000-000000000202');
    const created = asJournalEntryId('e0000001-0000-0000-0000-0000000000cc');

    it('attaches a deferred leg to the entry its sibling created in the same batch', async () => {
        const attach = vi.fn(() => Promise.resolve());
        const summary = await runSaveAll(
            [
                {
                    id: first,
                    bt: bt({ id: first }),
                    action: {
                        kind: 'categorize',
                        draft: { ...emptyDraft(), accountId: accSavings },
                    },
                },
                {
                    id: second,
                    bt: bt({ id: second }),
                    action: { kind: 'attachToCreated', generatorId: first },
                },
            ],
            {
                createCounterparty: vi.fn(),
                categorize: vi.fn(() => Promise.resolve(created)),
                attach,
                dismiss: vi.fn(),
            },
        );
        expect(summary).toEqual({ categorized: 1, attached: 1, dismissed: 0, failed: 0 });
        expect(attach).toHaveBeenCalledWith(second, created);
    });

    it('fails a deferred leg whose sibling did not save', async () => {
        const attach = vi.fn(() => Promise.resolve());
        const outcomes = new Map<BankTransactionId, SaveAllOutcome>();
        const summary = await runSaveAll(
            [
                {
                    id: first,
                    bt: bt({ id: first }),
                    action: {
                        kind: 'categorize',
                        draft: { ...emptyDraft(), accountId: accSavings },
                    },
                },
                {
                    id: second,
                    bt: bt({ id: second }),
                    action: { kind: 'attachToCreated', generatorId: first },
                },
            ],
            {
                createCounterparty: vi.fn(),
                categorize: vi.fn(() => Promise.reject(new Error('boom'))),
                attach,
                dismiss: vi.fn(),
                onRowResult: (id, outcome) => outcomes.set(id, outcome),
            },
        );
        expect(summary).toEqual({ categorized: 0, attached: 0, dismissed: 0, failed: 2 });
        expect(attach).not.toHaveBeenCalled();
        expect(outcomes.get(second)).toEqual({ ok: false, error: "The other leg didn't save" });
    });

    it('attaches to the chosen entry and continues past a refused attach', async () => {
        const attach = vi.fn((id: BankTransactionId) =>
            id === first ? Promise.reject(new Error('Already attached')) : Promise.resolve(),
        );
        const summary = await runSaveAll(
            [
                {
                    id: first,
                    bt: bt({ id: first }),
                    action: { kind: 'attach', journalEntryId: matchA.id },
                },
                {
                    id: second,
                    bt: bt({ id: second }),
                    action: { kind: 'attach', journalEntryId: matchB.id },
                },
            ],
            { createCounterparty: vi.fn(), categorize: vi.fn(), attach, dismiss: vi.fn() },
        );
        expect(summary).toEqual({ categorized: 0, attached: 1, dismissed: 0, failed: 1 });
        expect(attach).toHaveBeenNthCalledWith(2, second, matchB.id);
    });
});
