// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import {
    createMemoryHistory,
    createRootRoute,
    createRouter,
    RouterProvider,
} from '@tanstack/react-router';
import { I18nProvider } from '@lingui/react';
import { RouterProvider as AriaRouterProvider } from 'react-aria-components';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { accountsKeys, type Account } from '../api/accounts';
import { bankAccountsKeys, type BankAccount } from '../api/bankAccounts';
import {
    bankTransactionsKeys,
    type BankTransaction,
    type Suggestion,
} from '../api/bankTransactions';
import { counterpartiesKeys, type Counterparty } from '../api/counterparties';
import { currenciesKeys, type Currency } from '../api/currencies';
import { i18n } from '../i18n/i18n';
import { asAccountId, asBankAccountId, asBankTransactionId } from '../lib/domain';
import { ariaRouterProps } from '../lib/router';
import { BankTransactionsInbox } from './BankTransactionsInbox';

function account(id: string, name: string, overrides: Partial<Account> = {}): Account {
    return {
        id: asAccountId(id),
        name,
        code: id,
        type: 'Expense',
        currencyCode: 'EUR',
        isPostable: true,
        isLiquid: false,
        horizon: 'ShortTerm',
        parentId: null,
        icon: null,
        balance: { amount: 0, currencyCode: 'EUR' },
        bankAccount: null,
        ...overrides,
    };
}

function bankAccount(id: string, accountId: string, iban: string): BankAccount {
    return {
        id: asBankAccountId(id),
        type: 'Current',
        iban,
        accountNumber: null,
        cardIdentifier: null,
        fundingBankAccountId: null,
        bic: null,
        bankName: 'ING',
        accountHolderName: null,
        currencyCode: 'EUR',
        importerKey: 'ing',
        accountId: asAccountId(accountId),
        counterpartyId: null,
    };
}

function bankTransaction(
    id: string,
    bankAccountId: string,
    suggestion: Suggestion | null = null,
): BankTransaction {
    return {
        id: asBankTransactionId(id),
        bankAccountId: asBankAccountId(bankAccountId),
        bookingDate: '2026-01-15',
        money: { amount: -1250, currencyCode: 'EUR' },
        description: `Payment ${id}`,
        counterpartyName: null,
        counterpartyAccountNumber: null,
        valueDate: null,
        reference: null,
        mandateId: null,
        sepaCreditorId: null,
        foreignAmount: null,
        foreignCurrencyCode: null,
        exchangeRate: null,
        importerKey: 'ing',
        journalEntryId: null,
        dismissedAt: null,
        dismissedReason: null,
        matchingJournalEntry: null,
        loanPaymentHint: null,
        counterSideBankAccount: null,
        suggestion,
    };
}

const EUR: Currency = {
    code: 'EUR',
    name: 'Euro',
    minorUnitScale: 2,
    symbol: '€',
    accountCount: 0,
    bankAccountCount: 0,
};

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
    const queryClient = new QueryClient({
        defaultOptions: { queries: { retry: false, staleTime: Infinity } },
    });
    queryClient.setQueryData(bankTransactionsKeys.page(0, 50, 'Inbox', ''), {
        items: bankTransactions,
        totalCount: bankTransactions.length,
    });
    queryClient.setQueryData(accountsKeys.list(), accounts);
    queryClient.setQueryData(bankAccountsKeys.list(), bankAccounts);
    queryClient.setQueryData(counterpartiesKeys.list(), counterparties);
    queryClient.setQueryData(currenciesKeys.list(), new Map([['EUR', EUR]]));

    const router = createRouter({
        routeTree: createRootRoute({
            component: () => (
                <BankTransactionsInbox
                    page={1}
                    filter="Inbox"
                    q=""
                    hrefForPage={() => ({ to: '/' })}
                    onFilterChange={() => undefined}
                    onSearchChange={() => undefined}
                />
            ),
        }),
        history: createMemoryHistory({ initialEntries: ['/'] }),
    });

    return render(
        <QueryClientProvider client={queryClient}>
            <I18nProvider i18n={i18n}>
                <AriaRouterProvider {...ariaRouterProps(router)}>
                    <RouterProvider router={router} />
                </AriaRouterProvider>
            </I18nProvider>
        </QueryClientProvider>,
    );
}

const checking = account('1000', 'Checking', { type: 'Asset', isLiquid: true });
const groceries = account('5000', 'Groceries');
const ingChecking = bankAccount('ba-1', '1000', 'NL01INGB0001234567');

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
            bankTransactions: [bankTransaction('bt-1', 'ba-1')],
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
            bankTransactions: [bankTransaction('bt-1', 'ba-1')],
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
            bankTransactions: [bankTransaction('bt-1', 'ba-1')],
            accounts: [checking, groceries],
            bankAccounts: [ingChecking],
        });

        const row = await screen.findByRole('row', { name: 'Payment bt-1' });

        expect(within(row).getByText('ING · NL01INGB0001234567')).toBeDefined();
    });

    it('selects a row when the row itself is pressed', async () => {
        renderInbox({
            bankTransactions: [bankTransaction('bt-1', 'ba-1')],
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
                bankTransaction('bt-1', 'ba-1', {
                    accounts: [{ accountId: groceries.id, confidence: 0.9 }],
                    counterpartyId: null,
                    newCounterpartyName: null,
                    prefill: true,
                    support: 7,
                    isSelfTransfer: false,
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
                bankTransaction('bt-1', 'ba-1', {
                    accounts: [{ accountId: groceries.id, confidence: 0.3 }],
                    counterpartyId: null,
                    newCounterpartyName: 'Albert Heijn',
                    prefill: false,
                    support: 2,
                    isSelfTransfer: false,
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
