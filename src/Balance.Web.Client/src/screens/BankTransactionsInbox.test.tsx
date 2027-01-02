// @vitest-environment jsdom
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { accountsKeys, type Account } from '../api/accounts';
import { bankAccountsKeys, type BankAccount } from '../api/bankAccounts';
import { bankTransactionsKeys, type BankTransaction } from '../api/bankTransactions';
import { counterpartiesKeys, type Counterparty } from '../api/counterparties';
import { currenciesKeys } from '../api/currencies';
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

    it('offers a pre-filled row to Confirm suggestions instead of Save all', async () => {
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
        expect(screen.getByRole('button', { name: 'Confirm 1 suggestion' })).toBeDefined();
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
        await userEvent.click(within(row).getByRole('button', { name: 'Use Groceries' }));

        expect(within(row).getByText('ready')).toBeDefined();
        expect(screen.getByRole('button', { name: 'Save 1 row' })).toBeDefined();
    });
});
