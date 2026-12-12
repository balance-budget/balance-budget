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
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { accountsKeys, type Account } from '../api/accounts';
import { i18n } from '../i18n/i18n';
import { asAccountId } from '../lib/domain';
import { ariaRouterProps } from '../lib/router';
import { Accounts } from './Accounts';

function account(id: string, name: string): Account {
    return {
        id: asAccountId(id),
        name,
        code: '1000',
        type: 'Asset',
        currencyCode: 'EUR',
        isPostable: true,
        isLiquid: true,
        horizon: 'ShortTerm',
        parentId: null,
        icon: null,
        balance: { amount: 0, currencyCode: 'EUR' },
        bankAccount: null,
    };
}

function renderAccounts() {
    const queryClient = new QueryClient({
        defaultOptions: { queries: { retry: false, staleTime: Infinity } },
    });
    queryClient.setQueryData(accountsKeys.list(), [account('1', 'Checking')]);

    const router = createRouter({
        routeTree: createRootRoute({ component: Accounts }),
        history: createMemoryHistory({ initialEntries: ['/'] }),
    });

    render(
        <QueryClientProvider client={queryClient}>
            <I18nProvider i18n={i18n}>
                <AriaRouterProvider {...ariaRouterProps(router)}>
                    <RouterProvider router={router} />
                </AriaRouterProvider>
            </I18nProvider>
        </QueryClientProvider>,
    );
    return router;
}

beforeEach(() => {
    vi.stubGlobal(
        'fetch',
        vi.fn(() => new Promise<Response>(() => undefined)),
    );
});

afterEach(() => {
    vi.unstubAllGlobals();
});

describe('accounts tree', () => {
    it('stays on the page when a row action icon is pressed', async () => {
        const router = renderAccounts();

        const edit = await screen.findByRole('button', { name: 'Edit' });
        // Press the glyph: a press on a button's content must not reach the
        // navigating row.
        await userEvent.click(edit.querySelector('svg') ?? edit);

        expect(router.state.location.pathname).toBe('/');
    });
});
