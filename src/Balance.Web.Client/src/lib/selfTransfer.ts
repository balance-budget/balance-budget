/*
 * Counter-side pre-fill for an uncategorized BankTransaction (ADR 0013 steps 1
 * and 2). The server resolves the row's Counter-side BankAccount (ADR 0042);
 * this maps it onto what the Categorize page and the Inbox fill in, so the two
 * screens cannot drift on what counts as a self-transfer.
 */

import type { CounterSideBankAccount } from '../api/bankTransactions';
import type { AccountId, CounterpartyId } from './domain';

/**
 *   1. A Counter-side BankAccount that is one of your own makes the row a
 *      *self-transfer in progress*: the counter-side is that own-Account and
 *      the row submits with CounterpartyId = null.
 *   2. One that belongs to a Counterparty identifies it, and the suggestions
 *      supply the last-used counter-side Account(s).
 *   3. No Counter-side BankAccount resolves to `none`.
 */
export type OpenContext =
    | { kind: 'self-transfer'; prefilledAccountId: AccountId }
    | { kind: 'counterparty'; counterpartyId: CounterpartyId }
    | { kind: 'none' };

export function resolveOpenContext(counterSide: CounterSideBankAccount | null): OpenContext {
    if (counterSide?.accountId) {
        return { kind: 'self-transfer', prefilledAccountId: counterSide.accountId };
    }
    if (counterSide?.counterpartyId) {
        return { kind: 'counterparty', counterpartyId: counterSide.counterpartyId };
    }
    return { kind: 'none' };
}
