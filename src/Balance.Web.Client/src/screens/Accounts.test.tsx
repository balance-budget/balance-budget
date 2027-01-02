// @vitest-environment jsdom
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { accountsKeys } from '../api/accounts';
import { anAccount } from '../test-fixtures';
import { renderRoute, screen } from '../test-utils';
import { Accounts } from './Accounts';

function renderAccounts() {
    return renderRoute(Accounts, {
        queryData: [[accountsKeys.list(), [anAccount({ id: '1', name: 'Checking' })]]],
    }).router;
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
