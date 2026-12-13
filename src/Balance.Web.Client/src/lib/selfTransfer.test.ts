import { describe, expect, it } from 'vitest';
import type { BankAccount } from '../api/bankAccounts';
import {
    asAccountId,
    asBankAccountId,
    asCounterpartyId,
    type AccountId,
    type CounterpartyId,
} from './domain';
import { resolveCounterpartyByIban, resolveOpenContext } from './selfTransfer';

describe('resolveOpenContext', () => {
    const ownAccountId = asAccountId('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa');
    const counterpartyId = asCounterpartyId('cccccccc-cccc-cccc-cccc-cccccccccccc');

    function bankAccount(args: {
        id: string;
        iban: string | null;
        accountId?: AccountId | null;
        counterpartyId?: CounterpartyId | null;
    }): BankAccount {
        return {
            id: asBankAccountId(args.id),
            type: 'Current',
            iban: args.iban,
            accountNumber: null,
            cardIdentifier: null,
            fundingBankAccountId: null,
            bic: null,
            bankName: null,
            accountHolderName: null,
            currencyCode: null,
            importerKey: null,
            accountId: args.accountId ?? null,
            counterpartyId: args.counterpartyId ?? null,
        };
    }

    it('returns self-transfer when matched BankAccount.AccountId is non-null (ADR 0013 step 1)', () => {
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1',
            iban: 'NL00BANK0000000001',
            accountId: ownAccountId,
        });
        const result = resolveOpenContext('NL00BANK0000000001', [own]);
        expect(result).toEqual({ kind: 'self-transfer', prefilledAccountId: ownAccountId });
    });

    it('returns counterparty when matched BankAccount only has CounterpartyId (fall-through to step 2)', () => {
        const cpBa = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2',
            iban: 'NL00BANK0000000002',
            counterpartyId,
        });
        const result = resolveOpenContext('NL00BANK0000000002', [cpBa]);
        expect(result).toEqual({ kind: 'counterparty', counterpartyId });
    });

    it('returns none when CounterpartyAccountNumber is null (skip self-transfer check cleanly)', () => {
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1',
            iban: 'NL00BANK0000000001',
            accountId: ownAccountId,
        });
        expect(resolveOpenContext(null, [own])).toEqual({ kind: 'none' });
    });

    it('returns none on IBAN typo (no matching BankAccount)', () => {
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1',
            iban: 'NL00BANK0000000001',
            accountId: ownAccountId,
        });
        expect(resolveOpenContext('NL00BANK9999999999', [own])).toEqual({ kind: 'none' });
    });

    it('normalizes whitespace and case before comparing IBANs', () => {
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1',
            iban: 'NL00 BANK 0000 0000 01',
            accountId: ownAccountId,
        });
        const result = resolveOpenContext('nl00bank0000000001', [own]);
        expect(result).toEqual({ kind: 'self-transfer', prefilledAccountId: ownAccountId });
    });

    it('prefers self-transfer when an own-account match exists even if a counterparty BA shares the IBAN', () => {
        // Defensive: ADR 0010 keeps AccountId / CounterpartyId mutually exclusive on a
        // single BankAccount, but the resolver must still pick the own-account row when
        // both shapes appear under the same IBAN across rows (e.g. legacy data).
        const cpBa = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2',
            iban: 'NL00BANK0000000003',
            counterpartyId,
        });
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb3',
            iban: 'NL00BANK0000000003',
            accountId: ownAccountId,
        });
        const result = resolveOpenContext('NL00BANK0000000003', [cpBa, own]);
        expect(result).toEqual({ kind: 'self-transfer', prefilledAccountId: ownAccountId });
    });
});

describe('resolveCounterpartyByIban', () => {
    const counterpartyId = asCounterpartyId('cccccccc-cccc-cccc-cccc-cccccccccccc');
    const ownAccountId = asAccountId('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa');

    function bankAccount(args: {
        id: string;
        iban: string | null;
        accountId?: AccountId | null;
        counterpartyId?: CounterpartyId | null;
    }): BankAccount {
        return {
            id: asBankAccountId(args.id),
            type: 'Current',
            iban: args.iban,
            accountNumber: null,
            cardIdentifier: null,
            fundingBankAccountId: null,
            bic: null,
            bankName: null,
            accountHolderName: null,
            currencyCode: null,
            importerKey: null,
            accountId: args.accountId ?? null,
            counterpartyId: args.counterpartyId ?? null,
        };
    }

    it('returns the CounterpartyId linked to a matching BankAccount IBAN (case/spaces insensitive)', () => {
        const cpBa = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2',
            iban: 'nl00 bank 1234 5678 90',
            counterpartyId,
        });
        expect(resolveCounterpartyByIban('NL00BANK1234567890', [cpBa])).toBe(counterpartyId);
    });

    it('returns null when no IBAN is supplied', () => {
        expect(resolveCounterpartyByIban(null, [])).toBeNull();
    });

    it('returns null for an own-account IBAN, so a self-transfer is never read as a counterparty', () => {
        const own = bankAccount({
            id: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1',
            iban: 'NL00BANK0000000001',
            accountId: ownAccountId,
        });
        expect(resolveCounterpartyByIban('NL00BANK0000000001', [own])).toBeNull();
    });
});
