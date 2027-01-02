import { describe, expect, it } from 'vitest';
import type { Suggestion } from '../api/bankTransactions';
import type { LoanProposal } from '../api/loans';
import { asAccountId, asCounterpartyId, asLoanId, asLoanPartId } from '../lib/domain';
import {
    buildRequest,
    formatMagnitudeFor,
    initialForm,
    linesFromLoanProposal,
} from './bankTransactionCategorize.state';

function suggestionFor(overrides: Partial<Suggestion>): Suggestion {
    return {
        accounts: [],
        counterpartyId: null,
        newCounterpartyName: null,
        prefill: false,
        support: 0,
        isSelfTransfer: false,
        ...overrides,
    };
}

const formatTwoDecimals = formatMagnitudeFor(2);

describe('initialForm', () => {
    it('pre-fills the single line amount with the absolute BT magnitude', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: 'AH groceries',
            suggestion: null,
            btAmountMinor: -4200,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.lines).toHaveLength(1);
        expect(form.lines[0]?.amount).toBe('42.00');
        expect(form.lines[0]?.accountId).toBeNull();
    });

    it('uses the booking date when provided', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: null,
            btAmountMinor: 100,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.date).toBe('2026-05-20');
    });

    it('falls back to today when booking date is empty', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '',
            description: '',
            suggestion: null,
            btAmountMinor: 100,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.date).toBe('2026-05-25');
    });

    it('seeds the resolved counterparty id in existing mode', () => {
        const cp = asCounterpartyId('11111111-1111-1111-1111-111111111111');
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: suggestionFor({ counterpartyId: cp }),
            btAmountMinor: 100,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.counterpartyMode).toBe('existing');
        expect(form.counterpartyId).toBe(cp);
    });

    it('uses the magnitude of a positive BT (incoming row)', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: 'Salary',
            suggestion: null,
            btAmountMinor: 250_000,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.lines[0]?.amount).toBe('2500.00');
    });
});

describe('initialForm suggestion pre-fill', () => {
    it('leaves the Account empty when the suggestion is not confident', () => {
        const groceries = asAccountId('33333333-3333-3333-3333-333333333333');
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: suggestionFor({ accounts: [{ accountId: groceries, confidence: 0.2 }] }),
            btAmountMinor: -25_000,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.lines[0]?.accountId).toBeNull();
    });

    it('opens a new Counterparty named after the statement when none is known', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: suggestionFor({ newCounterpartyName: 'Albert Heijn' }),
            btAmountMinor: -25_000,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.counterpartyMode).toBe('new');
        expect(form.newCounterpartyName).toBe('Albert Heijn');
    });

    it('seeds the line accountId for a self-transfer', () => {
        const savings = asAccountId('22222222-2222-2222-2222-222222222222');
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: suggestionFor({
                accounts: [{ accountId: savings, confidence: 1 }],
                prefill: true,
                isSelfTransfer: true,
            }),
            btAmountMinor: -25_000,
            formatMagnitude: formatTwoDecimals,
        });

        expect(form.lines).toHaveLength(1);
        expect(form.lines[0]?.accountId).toBe(savings);
        expect(form.lines[0]?.amount).toBe('250.00');
        expect(form.counterpartyMode).toBe('existing');
        expect(form.counterpartyId).toBeNull();
    });

    it('leaves the line accountId null without a suggestion', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: '',
            suggestion: null,
            btAmountMinor: -25_000,
            formatMagnitude: formatTwoDecimals,
        });
        expect(form.lines[0]?.accountId).toBeNull();
    });
});

describe('buildRequest', () => {
    const savings = asAccountId('22222222-2222-2222-2222-222222222222');

    it('accepts a self-transfer (existing mode, null counterpartyId) and emits null on the wire', () => {
        const form = initialForm({
            today: '2026-05-25',
            bookingDate: '2026-05-20',
            description: 'Transfer to savings',
            suggestion: null,
            btAmountMinor: -25_000,
            formatMagnitude: formatTwoDecimals,
        });
        const formWithAccount = {
            ...form,
            lines: form.lines.map(l => ({ ...l, accountId: savings })),
        };

        const result = buildRequest(formWithAccount, -25_000, 2);

        expect(result.ok).toBe(true);
        if (result.ok) {
            expect(result.request.counterpartyId).toBeNull();
            expect(result.request.newCounterparty).toBeNull();
            expect(result.request.lines).toHaveLength(1);
            expect(result.request.lines[0]?.amount).toBe(25_000);
        }
    });
});

// ── Loan mode (ADR-0025) ───────────────────────────────────────────────────

const partA = asLoanPartId('00000000-0000-7000-8000-00000000000a');
const partB = asLoanPartId('00000000-0000-7000-8000-00000000000b');
const partAccountA = asAccountId('00000000-0000-7000-8000-0000000000a1');
const partAccountB = asAccountId('00000000-0000-7000-8000-0000000000b1');
const interestAccount = asAccountId('00000000-0000-7000-8000-0000000000ee');

function proposal(): LoanProposal {
    return {
        loanId: asLoanId('00000000-0000-7000-8000-000000000001'),
        month: '2026-06-01',
        currencyCode: 'EUR',
        interestExpenseAccountId: interestAccount,
        lines: [
            {
                loanPartId: partA,
                label: 'Part 1',
                partAccountId: partAccountA,
                interest: 30_000,
                principal: 60_000,
                payment: 90_000,
            },
            {
                loanPartId: partB,
                label: 'Part 2',
                partAccountId: partAccountB,
                interest: 20_000,
                principal: 0, // interest-only
                payment: 20_000,
            },
        ],
        total: 110_000,
        depositSettlement: null,
    };
}

describe('linesFromLoanProposal', () => {
    it('emits a principal line per amortizing part and an interest line per part', () => {
        const lines = linesFromLoanProposal(proposal(), null, formatTwoDecimals);

        expect(lines).toHaveLength(3); // Part 2 is interest-only: no principal line
        expect(lines[0]).toMatchObject({
            accountId: partAccountA,
            amount: '600.00',
            loanPartId: partA,
        });
        expect(lines[1]).toMatchObject({
            accountId: interestAccount,
            amount: '300.00',
            loanPartId: partA,
        });
        expect(lines[2]).toMatchObject({
            accountId: interestAccount,
            amount: '200.00',
            loanPartId: partB,
        });
    });

    it('scopes to a subset of parts', () => {
        const lines = linesFromLoanProposal(proposal(), new Set([partB]), formatTwoDecimals);

        expect(lines).toHaveLength(1);
        expect(lines[0]).toMatchObject({ accountId: interestAccount, loanPartId: partB });
    });

    it('falls back to one empty line when nothing is included', () => {
        const lines = linesFromLoanProposal(proposal(), new Set(), formatTwoDecimals);

        expect(lines).toHaveLength(1);
        expect(lines[0]?.accountId).toBeNull();
    });

    it('appends a credit settlement line when the proposal carries a deposit settlement', () => {
        const depositAccount = asAccountId('00000000-0000-7000-8000-0000000000df');
        const withSettlement: LoanProposal = {
            ...proposal(),
            depositSettlement: { depositAccountId: depositAccount, amount: 12_000 },
        };

        const lines = linesFromLoanProposal(withSettlement, null, formatTwoDecimals);

        expect(lines).toHaveLength(4);
        expect(lines[3]).toMatchObject({
            accountId: depositAccount,
            amount: '120.00',
            credit: true,
        });
    });
});

describe('buildRequest with a deposit settlement', () => {
    it('nets the credit settlement so lines balance to the bank debit', () => {
        const depositAccount = asAccountId('00000000-0000-7000-8000-0000000000df');
        const withSettlement: LoanProposal = {
            ...proposal(),
            depositSettlement: { depositAccountId: depositAccount, amount: 12_000 },
        };
        // Gross 110_000 less the 12_000 settlement = 98_000 net debit on the statement.
        const form = initialForm({
            today: '2026-06-07',
            bookingDate: '2026-06-01',
            description: 'Monthly payment',
            suggestion: null,
            btAmountMinor: -98_000,
            formatMagnitude: formatTwoDecimals,
        });
        form.lines = linesFromLoanProposal(withSettlement, null, formatTwoDecimals);

        const result = buildRequest(form, -98_000, 2);

        expect(result.ok).toBe(true);
        if (!result.ok) return;
        // Counter-side debits are positive; the settlement is a negative (credit) deposit line.
        expect(result.request.lines.map(l => l.amount)).toEqual([60_000, 30_000, 20_000, -12_000]);
        expect(result.request.lines[3]?.accountId).toBe(depositAccount);
    });
});

describe('buildRequest with loan attributions', () => {
    it('carries each line attribution onto the wire', () => {
        const form = initialForm({
            today: '2026-06-07',
            bookingDate: '2026-06-01',
            description: 'Monthly payment',
            suggestion: null,
            btAmountMinor: -110_000,
            formatMagnitude: formatTwoDecimals,
        });
        form.lines = linesFromLoanProposal(proposal(), null, formatTwoDecimals);

        const result = buildRequest(form, -110_000, 2);

        expect(result.ok).toBe(true);
        if (!result.ok) return;
        expect(result.request.lines).toHaveLength(3);
        expect(result.request.lines.map(l => l.loanPartId)).toEqual([partA, partA, partB]);
        // Counter-side of a debit is positive; amounts editable but pre-filled exactly.
        expect(result.request.lines.map(l => l.amount)).toEqual([60_000, 30_000, 20_000]);
    });
});
