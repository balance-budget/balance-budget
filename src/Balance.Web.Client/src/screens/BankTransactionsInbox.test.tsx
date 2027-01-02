// @vitest-environment jsdom
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { accountsKeys, type Account } from '../api/accounts';
import { bankAccountsKeys, type BankAccount } from '../api/bankAccounts';
import {
    bankTransactionsKeys,
    type AttachMatch,
    type BankTransaction,
} from '../api/bankTransactions';
import { counterpartiesKeys, type Counterparty } from '../api/counterparties';
import { currenciesKeys } from '../api/currencies';
import { asJournalEntryId, asLoanId } from '../lib/domain';
import { aBankAccount, aBankTransaction, anAccount, EUR } from '../test-fixtures';
import { renderRoute, screen, within } from '../test-utils';
import { BankTransactionsInbox } from './BankTransactionsInbox';

function renderInbox({
    bankTransactions,
    accounts,
    bankAccounts,
    counterparties = [],
}: {
    bankTransactions: BankTransaction[];
    accounts: Account[];
    bankAccounts: BankAccount[];
    counterparties?: Counterparty[];
}) {
    return renderRoute(
        () => (
            <BankTransactionsInbox
                page={1}
                filter="Inbox"
                q=""
                onFilterChange={() => undefined}
                onSearchChange={() => undefined}
            />
        ),
        {
            queryData: [
                [
                    bankTransactionsKeys.page(0, 50, 'Inbox', ''),
                    { items: bankTransactions, totalCount: bankTransactions.length },
                ],
                [accountsKeys.list(), accounts],
                [bankAccountsKeys.list(), bankAccounts],
                [counterpartiesKeys.list(), counterparties],
                [currenciesKeys.list(), new Map([['EUR', EUR]])],
            ],
        },
    );
}

const checking = anAccount({ id: '1000', name: 'Checking' });
const groceries = anAccount({ id: '5000', name: 'Groceries', code: '5000', type: 'Expense' });
const ingChecking = aBankAccount({ id: 'ba-1', accountId: '1000' });
const savings = anAccount({ id: '1100', name: 'Savings', code: '1100' });

function aMatch(id: string, date: string): AttachMatch {
    return {
        id: asJournalEntryId(id),
        date,
        description: null,
        otherAccountId: savings.id,
        otherAccountName: savings.name,
    };
}

beforeEach(() => {
    // Everything the screen needs is seeded in the query cache; keep any request pending.
    vi.stubGlobal(
        'fetch',
        vi.fn(() => new Promise<Response>(() => undefined)),
    );
});

afterEach(() => {
    vi.unstubAllGlobals();
});

describe('bank transaction inbox', () => {
    it('does not select a row when one of its action icons is pressed', async () => {
        renderInbox({
            bankTransactions: [aBankTransaction({ id: 'bt-1', bankAccountId: 'ba-1' })],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        // Press the glyph, not the button itself: the press must not leak into
        // the row's selection even when its target is the button's content.
        const dismiss = within(row).getByRole('button', { name: 'Dismiss' });
        const glyph = dismiss.querySelector('svg');
        expect(glyph).not.toBeNull();
        await userEvent.click(glyph ?? dismiss);

        expect(row.getAttribute('aria-selected')).toBe('false');
    });

    it('does not select a row when the edit link is pressed', async () => {
        renderInbox({
            bankTransactions: [aBankTransaction({ id: 'bt-1', bankAccountId: 'ba-1' })],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        const edit = within(row).getByRole('link', { name: 'Edit details' });
        await userEvent.click(edit.querySelector('svg') ?? edit);

        expect(row.getAttribute('aria-selected')).toBe('false');
    });

    it('shows the bank account each row was imported from', async () => {
        renderInbox({
            bankTransactions: [aBankTransaction({ id: 'bt-1', bankAccountId: 'ba-1' })],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });

        expect(within(row).getByText('ING · NL01INGB0001234567')).toBeDefined();
    });

    it('selects a row when the row itself is pressed', async () => {
        renderInbox({
            bankTransactions: [aBankTransaction({ id: 'bt-1', bankAccountId: 'ba-1' })],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        await userEvent.click(within(row).getByText('Payment bt-1'));

        expect(row.getAttribute('aria-selected')).toBe('true');
    });

    it('offers a pre-filled row to Confirm instead of Save all', async () => {
        renderInbox({
            bankTransactions: [
                aBankTransaction({
                    id: 'bt-1',
                    bankAccountId: 'ba-1',
                    suggestion: {
                        accounts: [{ accountId: groceries.id, confidence: 0.9 }],
                        counterpartyId: null,
                        newCounterpartyName: null,
                        prefill: true,
                        support: 7,
                        isSelfTransfer: false,
                    },
                }),
            ],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });

        expect(within(row).getByText('suggested')).toBeDefined();
        expect(screen.getByRole('button', { name: 'Confirm 1' })).toBeDefined();
        expect(screen.queryByRole('button', { name: /Save/ })).toBeNull();
    });

    it('fills the Account from a suggested candidate when the row is not pre-filled', async () => {
        renderInbox({
            bankTransactions: [
                aBankTransaction({
                    id: 'bt-1',
                    bankAccountId: 'ba-1',
                    suggestion: {
                        accounts: [{ accountId: groceries.id, confidence: 0.3 }],
                        counterpartyId: null,
                        newCounterpartyName: 'Albert Heijn',
                        prefill: false,
                        support: 2,
                        isSelfTransfer: false,
                    },
                }),
            ],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        expect(within(row).getByText('New: Albert Heijn →')).toBeDefined();
        expect(within(row).queryByRole('combobox', { name: 'Account' })).toBeNull();
        await userEvent.click(within(row).getByRole('button', { name: 'Use Groceries' }));

        expect(within(row).getByText('ready')).toBeDefined();
        expect(screen.getByRole('button', { name: 'Save 1 row' })).toBeDefined();
    });

    it('pre-selects the only matching entry and offers it to Confirm', async () => {
        renderInbox({
            bankTransactions: [
                aBankTransaction({
                    id: 'bt-1',
                    bankAccountId: 'ba-1',
                    attachMatches: [aMatch('je-1', '2026-01-14')],
                }),
            ],
            accounts: [checking, groceries, savings],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });

        expect(within(row).getByText('matched')).toBeDefined();
        expect(within(row).queryByRole('combobox', { name: 'Counterparty' })).toBeNull();
        expect(screen.getByRole('button', { name: 'Confirm 1' })).toBeDefined();
    });

    it('saves the entry picked from several matches', async () => {
        renderInbox({
            bankTransactions: [
                aBankTransaction({
                    id: 'bt-1',
                    bankAccountId: 'ba-1',
                    attachMatches: [aMatch('je-1', '2026-01-14'), aMatch('je-2', '2026-01-16')],
                }),
            ],
            accounts: [checking, groceries, savings],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        expect(screen.queryByRole('button', { name: /Confirm/ })).toBeNull();

        expect(within(row).getByRole('button', { name: 'Create new entry instead' })).toBeDefined();
        const [first] = within(row).getAllByRole('button', { name: /Savings/ });
        expect(first).toBeDefined();
        if (first) await userEvent.click(first);

        expect(within(row).getByText('ready')).toBeDefined();
        expect(screen.getByRole('button', { name: 'Save 1 row' })).toBeDefined();
    });

    it('stages a single-row dismiss as a draft', async () => {
        renderInbox({
            bankTransactions: [aBankTransaction({ id: 'bt-1', bankAccountId: 'ba-1' })],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });
        await userEvent.click(within(row).getByRole('button', { name: 'Dismiss' }));
        await userEvent.type(await screen.findByLabelText(/Reason/), 'test row');
        await userEvent.click(screen.getByRole('button', { name: 'Dismiss 1 row' }));

        expect(within(row).getByText('will dismiss')).toBeDefined();
        expect(screen.getByRole('button', { name: 'Save 1 row' })).toBeDefined();
    });

    it('routes a Loan payment hint to the loan-aware categorize mode', async () => {
        renderInbox({
            bankTransactions: [
                aBankTransaction({
                    id: 'bt-1',
                    bankAccountId: 'ba-1',
                    loanPaymentHint: { loanId: asLoanId('loan-1'), loanName: 'Mortgage' },
                }),
            ],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });

        expect(within(row).getByRole('link', { name: 'Mortgage' })).toBeDefined();
        expect(within(row).queryByRole('combobox', { name: 'Counterparty' })).toBeNull();

        await userEvent.click(within(row).getByRole('button', { name: 'Categorize normally' }));
        expect(within(row).getByRole('combobox', { name: 'Counterparty' })).toBeDefined();
    });
});
