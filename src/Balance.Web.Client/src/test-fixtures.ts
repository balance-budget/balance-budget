/*
 * Builders for the view models tests render. Each returns a complete, valid value
 * and takes overrides for the fields a test cares about; ids are plain strings and
 * are branded here.
 */

import type { Account } from './api/accounts';
import type { BankAccount } from './api/bankAccounts';
import type { BankTransaction } from './api/bankTransactions';
import type { Currency } from './api/currencies';
import { asAccountId, asBankAccountId, asBankTransactionId, asCounterpartyId } from './lib/domain';

type AccountOverrides = Partial<Omit<Account, 'id' | 'parentId'>> & {
    id?: string;
    parentId?: string | null;
};

export function anAccount(overrides: AccountOverrides = {}): Account {
    const { id = '1000', parentId = null, ...rest } = overrides;
    return {
        name: 'Account',
        code: '1000',
        type: 'Asset',
        currencyCode: 'EUR',
        isPostable: true,
        isLiquid: true,
        horizon: 'ShortTerm',
        icon: null,
        balance: { amount: 0, currencyCode: 'EUR' },
        bankAccount: null,
        ...rest,
        id: asAccountId(id),
        parentId: parentId === null ? null : asAccountId(parentId),
    };
}

type BankAccountOverrides = Partial<Omit<BankAccount, 'id' | 'accountId' | 'counterpartyId'>> & {
    id?: string;
    accountId?: string | null;
    counterpartyId?: string | null;
};

export function aBankAccount(overrides: BankAccountOverrides = {}): BankAccount {
    const { id = 'ba-1', accountId = null, counterpartyId = null, ...rest } = overrides;
    return {
        type: 'Current',
        iban: 'NL01INGB0001234567',
        accountNumber: null,
        cardIdentifier: null,
        fundingBankAccountId: null,
        bic: null,
        bankName: 'ING',
        accountHolderName: null,
        currencyCode: 'EUR',
        importerKey: 'ing',
        ...rest,
        id: asBankAccountId(id),
        accountId: accountId === null ? null : asAccountId(accountId),
        counterpartyId: counterpartyId === null ? null : asCounterpartyId(counterpartyId),
    };
}

type BankTransactionOverrides = Partial<Omit<BankTransaction, 'id' | 'bankAccountId'>> & {
    id?: string;
    bankAccountId?: string;
};

export function aBankTransaction(overrides: BankTransactionOverrides = {}): BankTransaction {
    const { id = 'bt-1', bankAccountId = 'ba-1', ...rest } = overrides;
    return {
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
        suggestion: null,
        ...rest,
        id: asBankTransactionId(id),
        bankAccountId: asBankAccountId(bankAccountId),
    };
}

export const EUR: Currency = {
    code: 'EUR',
    name: 'Euro',
    minorUnitScale: 2,
    symbol: '€',
    accountCount: 0,
    bankAccountCount: 0,
};
