import { describe, expect, it } from 'vitest';
import { asAccountId, asBankAccountId, asCounterpartyId } from './domain';
import { resolveOpenContext } from './selfTransfer';

const bankAccountId = asBankAccountId('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1');
const ownAccountId = asAccountId('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1');
const counterpartyId = asCounterpartyId('cccccccc-cccc-cccc-cccc-ccccccccccc1');

describe('resolveOpenContext', () => {
    it('returns none when the row has no counter-side bank account', () => {
        expect(resolveOpenContext(null)).toEqual({ kind: 'none' });
    });

    it('returns self-transfer when the counter-side bank account is one of yours', () => {
        expect(
            resolveOpenContext({
                id: bankAccountId,
                accountId: ownAccountId,
                counterpartyId: null,
            }),
        ).toEqual({ kind: 'self-transfer', prefilledAccountId: ownAccountId });
    });

    it('returns counterparty when the counter-side bank account belongs to a counterparty', () => {
        expect(resolveOpenContext({ id: bankAccountId, accountId: null, counterpartyId })).toEqual({
            kind: 'counterparty',
            counterpartyId,
        });
    });
});
