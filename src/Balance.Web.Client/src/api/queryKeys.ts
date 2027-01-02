import type { QueryClient } from '@tanstack/react-query';

/**
 * The root query key of every cached resource. Each `api/*` module builds its own
 * key factory on its root; a mutation that changes another resource invalidates
 * that resource through its root here, so api modules never import each other for
 * their keys.
 */
export const queryRoots = {
    accounts: ['accounts'],
    admin: ['admin'],
    auth: ['auth'],
    bankAccounts: ['bank-accounts'],
    bankTransactions: ['bank-transactions'],
    counterparties: ['counterparties'],
    currencies: ['currencies'],
    dashboard: ['dashboard'],
    journalEntries: ['journal-entries'],
    loans: ['loans'],
    outlook: ['outlook'],
    reports: ['reports'],
    search: ['search'],
} as const;

export type QueryRoot = keyof typeof queryRoots;

/**
 * Every resource derived from journal lines. A write that posts, moves or removes a
 * line (a journal entry edit, a categorize, an attach) invalidates all of them.
 */
export const LEDGER_ROOTS: readonly QueryRoot[] = [
    'accounts',
    'bankAccounts',
    'bankTransactions',
    'counterparties',
    'dashboard',
    'journalEntries',
    'loans',
    'outlook',
    'reports',
];

/** Invalidates the given resources in parallel. */
export async function invalidate(
    queryClient: QueryClient,
    roots: readonly QueryRoot[],
): Promise<void> {
    await Promise.all(
        roots.map(root => queryClient.invalidateQueries({ queryKey: queryRoots[root] })),
    );
}
