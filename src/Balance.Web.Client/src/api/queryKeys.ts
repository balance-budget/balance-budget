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
