// @vitest-environment jsdom
import { describe, expect, it } from 'vitest';
import { accountsKeys } from '../api/accounts';
import { authKeys } from '../api/auth';
import { anAccount } from '../test-fixtures';
import { renderRoute, screen } from '../test-utils';
import { Sidebar } from './Sidebar';

/*
 * The sidebar tree has the most bespoke row content in the app (avatar, balance,
 * an expand button that must stay outside the anchor), so it is where an account
 * row is most likely to lose its link and quietly go back to being a div that
 * cannot be opened in a new tab (ADR-0040).
 */

function renderSidebar() {
    return renderRoute(() => <Sidebar open onClose={() => undefined} />, {
        queryData: [
            [
                accountsKeys.list(),
                [
                    anAccount({
                        id: '1',
                        name: 'Checking',
                        balance: { amount: 12_345, currencyCode: 'EUR' },
                    }),
                ],
            ],
            [authKeys.me(), null],
        ],
    });
}

describe('sidebar account tree', () => {
    it('renders each account as a link to its register', async () => {
        renderSidebar();

        const link = await screen.findByRole('link', { name: /Checking/ });

        expect(link.tagName).toBe('A');
        expect(link.getAttribute('href')).toContain('/accounts/1');
    });
});

describe('sidebar navigation', () => {
    it('marks only the current page as the current link', async () => {
        renderSidebar();

        const dashboard = await screen.findByRole('link', { name: 'Dashboard' });

        expect(dashboard.getAttribute('aria-current')).toBe('page');
        expect(
            screen.getByRole('link', { name: 'Activity' }).getAttribute('aria-current'),
        ).toBeNull();
    });
});
