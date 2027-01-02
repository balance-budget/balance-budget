import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { ToOptions } from '@tanstack/react-router';
import { asRoutePath } from '../lib/router';
import type { components } from '../lib/api-types.gen';
import {
    asAccountId,
    asBankAccountId,
    asCounterpartyId,
    asJournalEntryId,
    type AccountId,
    type AccountType,
    type BankAccountId,
    type BankAccountType,
    type CounterpartyId,
    type JournalEntryId,
} from '../lib/domain';
import { getJson, withQuery } from '../lib/http';
import { toPage, type Page } from '../lib/paging';
import { queryRoots } from './queryKeys';

type WireSearchOutput = components['schemas']['SearchOutput'];

export type AccountHit = {
    id: AccountId;
    name: string;
    accountType: AccountType;
};

export type CounterpartyHit = {
    id: CounterpartyId;
    name: string;
};

export type BankAccountHit = {
    id: BankAccountId;
    type: BankAccountType;
    iban: string | null;
    accountNumber: string | null;
    cardIdentifier: string | null;
    bankName: string | null;
    accountHolderName: string | null;
};

export type JournalEntryHit = {
    id: JournalEntryId;
    date: string;
    description: string | null;
};

export type PageHit = {
    label: string;
    route: ToOptions['to'];
};

export type SearchResult = {
    accounts: Page<AccountHit>;
    counterparties: Page<CounterpartyHit>;
    bankAccounts: Page<BankAccountHit>;
    journalEntries: Page<JournalEntryHit>;
    pages: Page<PageHit>;
};

function toAccount(wire: WireSearchOutput['accounts']['items'][number]): AccountHit {
    return {
        id: asAccountId(wire.id),
        name: wire.name,
        accountType: wire.accountType,
    };
}

function toCounterparty(
    wire: WireSearchOutput['counterparties']['items'][number],
): CounterpartyHit {
    return { id: asCounterpartyId(wire.id), name: wire.name };
}

function toBankAccount(wire: WireSearchOutput['bankAccounts']['items'][number]): BankAccountHit {
    return {
        id: asBankAccountId(wire.id),
        type: wire.type,
        iban: wire.iban,
        accountNumber: wire.accountNumber,
        cardIdentifier: wire.cardIdentifier,
        bankName: wire.bankName,
        accountHolderName: wire.accountHolderName,
    };
}

function toJournalEntry(
    wire: WireSearchOutput['journalEntries']['items'][number],
): JournalEntryHit {
    return { id: asJournalEntryId(wire.id), date: wire.date, description: wire.description };
}

function toPageHit(wire: WireSearchOutput['pages']['items'][number]): PageHit {
    return { label: wire.label, route: asRoutePath(wire.route) };
}

export const searchKeys = {
    all: queryRoots.search,
    query: (q: string) => [...searchKeys.all, q] as const,
};

/**
 * Launcher query. The minimum length is enforced in the hook itself (queries
 * shorter than 2 chars are disabled) so the SPA never fires a request the
 * server would reject with 400 anyway.
 */
export function useSearch(q: string) {
    const trimmed = q.trim();
    const enabled = trimmed.length >= 2;
    return useQuery({
        queryKey: searchKeys.query(trimmed),
        placeholderData: keepPreviousData,
        enabled,
        queryFn: async ({ signal }): Promise<SearchResult> => {
            const wire = await getJson<WireSearchOutput>(
                withQuery('/api/search', { q: trimmed }),
                signal,
                'search',
            );
            return {
                accounts: toPage(wire.accounts, toAccount),
                counterparties: toPage(wire.counterparties, toCounterparty),
                bankAccounts: toPage(wire.bankAccounts, toBankAccount),
                journalEntries: toPage(wire.journalEntries, toJournalEntry),
                pages: toPage(wire.pages, toPageHit),
            };
        },
    });
}
