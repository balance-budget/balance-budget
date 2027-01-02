import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { toBankTransactionDetail, type BankTransactionDetail } from './bankTransactions';
import type { components } from '../lib/api-types.gen';
import {
    type AccountId,
    type CounterpartyId,
    type JournalEntryId,
    type JournalLineId,
    type ReconciliationStatus,
    asAccountId,
    asCounterpartyId,
    asJournalEntryId,
    asJournalLineId,
} from '../lib/domain';
import { deleteJson, getJson, postJson, putJson, withQuery } from '../lib/http';
import { toNumber } from '../lib/money';
import { toPage, type Page } from '../lib/paging';
import { invalidate, LEDGER_ROOTS, queryRoots } from './queryKeys';

type WireCreateRequest = components['schemas']['CreateJournalEntryRequest'];
type WireReplaceRequest = components['schemas']['ReplaceJournalEntryRequest'];
type WireEntry = components['schemas']['JournalEntryOutput'];
type WireEntryDetail = components['schemas']['JournalEntryDetailOutput'];
type WirePagedEntries = components['schemas']['PagedOutputOfJournalEntryOutput'];
type WireLine = components['schemas']['JournalLineOutput'];

export type JournalLine = {
    id: JournalLineId;
    accountId: AccountId;
    accountName: string;
    amount: number;
    reconciliationStatus: ReconciliationStatus;
    description: string | null;
};

export type JournalEntry = {
    id: JournalEntryId;
    date: string;
    description: string | null;
    counterpartyId: CounterpartyId | null;
    counterpartyName: string | null;
    lines: JournalLine[];
    hasBankTransactions: boolean;
};

export type JournalEntryDetail = JournalEntry & {
    bankTransactions: BankTransactionDetail[];
};

/** Optional list narrowing, AND-combined with the `q` search. `accountId` matches
 *  entries with at least one line on the account or its descendants (ADR-0019);
 *  `from`/`to` bound the entry date inclusively ('' means unbounded). */
export type JournalEntriesFilters = {
    counterpartyId?: CounterpartyId | null;
    accountId?: AccountId | null;
    from?: string;
    to?: string;
};

export const journalEntriesKeys = {
    all: queryRoots.journalEntries,
    page: (skip: number, take: number, q: string, filters: JournalEntriesFilters) =>
        [
            ...journalEntriesKeys.all,
            'page',
            {
                skip,
                take,
                q,
                counterpartyId: filters.counterpartyId ?? null,
                accountId: filters.accountId ?? null,
                from: filters.from ?? '',
                to: filters.to ?? '',
            },
        ] as const,
    detail: (id: JournalEntryId) => [...journalEntriesKeys.all, 'detail', id] as const,
};

function toLine(wire: WireLine): JournalLine {
    const amount = toNumber(wire.amount);
    return {
        id: asJournalLineId(wire.id),
        accountId: asAccountId(wire.accountId),
        accountName: wire.accountName,
        amount,
        reconciliationStatus: wire.reconciliationStatus,
        description: wire.description,
    };
}

function toEntry(wire: WireEntry): JournalEntry {
    return {
        id: asJournalEntryId(wire.id),
        date: wire.date,
        description: wire.description,
        counterpartyId: wire.counterpartyId ? asCounterpartyId(wire.counterpartyId) : null,
        counterpartyName: wire.counterpartyName,
        lines: wire.lines.map(toLine),
        hasBankTransactions: wire.hasBankTransactions,
    };
}

function toEntryDetail(wire: WireEntryDetail): JournalEntryDetail {
    const bankTransactions = wire.bankTransactions.map(toBankTransactionDetail);
    return {
        id: asJournalEntryId(wire.id),
        date: wire.date,
        description: wire.description,
        counterpartyId: wire.counterpartyId ? asCounterpartyId(wire.counterpartyId) : null,
        counterpartyName: wire.counterpartyName,
        lines: wire.lines.map(toLine),
        hasBankTransactions: bankTransactions.length > 0,
        bankTransactions,
    };
}

export function useJournalEntriesPage(
    skip: number,
    take: number,
    q: string,
    filters: JournalEntriesFilters = {},
) {
    return useQuery({
        queryKey: journalEntriesKeys.page(skip, take, q, filters),
        placeholderData: keepPreviousData,
        queryFn: async ({ signal }): Promise<Page<JournalEntry>> => {
            const wire = await getJson<WirePagedEntries>(
                withQuery('/api/journal-entries', {
                    skip,
                    take,
                    q,
                    counterpartyId: filters.counterpartyId,
                    accountId: filters.accountId,
                    from: filters.from,
                    to: filters.to,
                }),
                signal,
                'load journal entries',
            );
            return toPage(wire, toEntry);
        },
    });
}

export function useJournalEntry(id: JournalEntryId) {
    return useQuery({
        queryKey: journalEntriesKeys.detail(id),
        queryFn: async ({ signal }) => {
            const wire = await getJson<WireEntryDetail>(
                `/api/journal-entries/${id}`,
                signal,
                'load journal entry',
            );
            return toEntryDetail(wire);
        },
    });
}

export function useCreateJournalEntry() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (input: WireCreateRequest) => {
            const wire = await postJson<WireEntryDetail>(
                '/api/journal-entries',
                input,
                'create journal entry',
            );
            return toEntryDetail(wire);
        },
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
    });
}

export function useReplaceJournalEntry() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (args: { id: JournalEntryId; request: WireReplaceRequest }) => {
            const wire = await putJson<WireEntryDetail>(
                `/api/journal-entries/${args.id}`,
                args.request,
                'update journal entry',
            );
            return toEntryDetail(wire);
        },
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
    });
}

export function useDeleteJournalEntry() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (id: JournalEntryId) => {
            await deleteJson(`/api/journal-entries/${id}`, 'delete journal entry');
        },
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
    });
}
