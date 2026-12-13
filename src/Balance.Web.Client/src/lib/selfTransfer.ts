/*
 * Counter-side resolution for an uncategorized BankTransaction (ADR 0013
 * steps 1 and 2). Shared by the Categorize detail page and the Inbox so the
 * two screens cannot drift on what counts as a self-transfer.
 */

import type { BankAccount } from '../api/bankAccounts';
import type { AccountId, CounterpartyId } from './domain';

/**
 * Resolve the "open BT" projection per ADR 0013 step 1 / step 2.
 *
 *   1. If the BT's CounterpartyAccountNumber exact-matches a BankAccount whose
 *      AccountId IS NOT NULL, this is a *self-transfer in progress*: the
 *      counter-side is that own-Account and the row submits with
 *      CounterpartyId = null.
 *   2. Else if the matched BankAccount has CounterpartyId IS NOT NULL, the
 *      counterparty is identified and the suggestions supply the last-used
 *      counter-side Account(s).
 *   3. Otherwise (null IBAN, no match, or a BankAccount with neither side
 *      set) the resolver returns `none`.
 *
 * Whitespace and casing are normalized before comparison to match the import
 * paths' lenient IBAN handling.
 */
export type OpenContext =
    | { kind: 'self-transfer'; prefilledAccountId: AccountId }
    | { kind: 'counterparty'; counterpartyId: CounterpartyId }
    | { kind: 'none' };

export function resolveOpenContext(
    counterpartyAccountNumber: string | null,
    bankAccounts: readonly BankAccount[],
): OpenContext {
    const normalized = normalizeIban(counterpartyAccountNumber);
    if (normalized === null) return { kind: 'none' };

    // Two passes: self-transfer wins over a same-IBAN counterparty row if both
    // exist (ADR 0010 keeps them mutually exclusive on one BankAccount, but
    // we don't want the order of `bankAccounts` deciding which side wins).
    let counterpartyCandidate: CounterpartyId | null = null;
    for (const ba of bankAccounts) {
        if (normalizeIban(ba.iban) !== normalized) continue;
        if (ba.accountId !== null) {
            return { kind: 'self-transfer', prefilledAccountId: ba.accountId };
        }
        if (ba.counterpartyId !== null && counterpartyCandidate === null) {
            counterpartyCandidate = ba.counterpartyId;
        }
    }
    return counterpartyCandidate === null
        ? { kind: 'none' }
        : { kind: 'counterparty', counterpartyId: counterpartyCandidate };
}

/** The Counterparty owning the BankAccount with this IBAN, or null when the
 *  IBAN is unknown or belongs to one of your own Accounts. */
export function resolveCounterpartyByIban(
    iban: string | null,
    bankAccounts: readonly BankAccount[],
): CounterpartyId | null {
    const context = resolveOpenContext(iban, bankAccounts);
    return context.kind === 'counterparty' ? context.counterpartyId : null;
}

/** The own-Account behind this IBAN, or null when the IBAN is unknown or
 *  belongs to a Counterparty. */
export function resolveOwnAccountByIban(
    iban: string | null,
    bankAccounts: readonly BankAccount[],
): AccountId | null {
    const context = resolveOpenContext(iban, bankAccounts);
    return context.kind === 'self-transfer' ? context.prefilledAccountId : null;
}

export function normalizeIban(iban: string | null | undefined): string | null {
    if (!iban) return null;
    const normalized = iban.replace(/\s+/g, '').toUpperCase();
    return normalized.length === 0 ? null : normalized;
}
