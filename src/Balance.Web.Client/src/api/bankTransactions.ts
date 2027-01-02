import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { components } from '../lib/api-types.gen';
import {
    asAccountId,
    asBankAccountId,
    asBankTransactionId,
    asCounterpartyId,
    asJournalEntryId,
    asLoanId,
    type AccountId,
    type BankAccountId,
    type BankTransactionId,
    type CounterpartyId,
    type JournalEntryId,
    type LoanId,
} from '../lib/domain';
import { getJson, postJson } from '../lib/http';
import { toMoney, toNumber, type Money } from '../lib/money';
import type { Page } from '../lib/paging';
import { queryRoots } from './queryKeys';

type WireBankTransaction = components['schemas']['BankTransactionOutput'];
type WirePagedBankTransactions = components['schemas']['PagedOutputOfBankTransactionOutput'];
type WireBankTransactionDetail = components['schemas']['BankTransactionDetailOutput'];
type WireBankTransactionMetadataEntry = components['schemas']['BankTransactionMetadataEntryOutput'];
type WireCategorizeRequest = components['schemas']['CategorizeBankTransactionRequest'];
type WireJournalEntry = components['schemas']['JournalEntryOutput'];
type WireJournalEntryDetail = components['schemas']['JournalEntryDetailOutput'];
type WireAttachHint = components['schemas']['AttachHintOutput'];
type WireAttachCandidate = components['schemas']['AttachCandidateOutput'];
type WireCounterSideBankAccount = components['schemas']['CounterSideBankAccountOutput'];
type WireSuggestion = components['schemas']['SuggestionOutput'];

// Mirrors the BankTransactionListFilter enum on the server. The wire type
// allows null (openapi-typescript marks query-string enums as nullable), so we
// re-state it as a non-nullable view-model.
export type BankTransactionFilter = 'Inbox' | 'Matched' | 'Dismissed' | 'All';

export const BANK_TRANSACTION_FILTERS: readonly BankTransactionFilter[] = [
    'Inbox',
    'Matched',
    'Dismissed',
    'All',
] as const;

export type BankTransaction = {
    id: BankTransactionId;
    bankAccountId: BankAccountId;
    bookingDate: string;
    money: Money;
    description: string;
    counterpartyName: string | null;
    counterpartyAccountNumber: string | null;
    valueDate: string | null;
    reference: string | null;
    mandateId: string | null;
    sepaCreditorId: string | null;
    foreignAmount: number | null;
    foreignCurrencyCode: string | null;
    exchangeRate: number | null;
    importerKey: string | null;
    journalEntryId: JournalEntryId | null;
    dismissedAt: string | null;
    dismissedReason: string | null;
    matchingJournalEntry: AttachHint | null;
    loanPaymentHint: LoanPaymentHint | null;
    counterSideBankAccount: CounterSideBankAccount | null;
    suggestion: Suggestion | null;
};

/** Learned Suggestion for an uncategorized row (ADR-0043). */
export type Suggestion = {
    /** Up to three candidate counter-side Accounts, best first. */
    accounts: { accountId: AccountId; confidence: number }[];
    /** An existing Counterparty for the row, or null when there is none to name. */
    counterpartyId: CounterpartyId | null;
    /** A default name for a new Counterparty when no existing one is known. */
    newCounterpartyName: string | null;
    /** The row may arrive filled in: both guesses passed this install's cutoffs. */
    prefill: boolean;
    /** Similar past entries behind the first Account. */
    support: number;
    isSelfTransfer: boolean;
};

/** The BankAccount the row's counterparty account number resolves to (ADR-0042).
 *  Exactly one of `accountId` (one of yours) and `counterpartyId` is set. */
export type CounterSideBankAccount = {
    id: BankAccountId;
    accountId: AccountId | null;
    counterpartyId: CounterpartyId | null;
};

export type AttachHint = {
    id: JournalEntryId;
    date: string;
    description: string | null;
    otherAccountId: AccountId;
    otherAccountName: string;
};

/** Inbox hint that a row looks like a Loan payment from a known lender (ADR-0025). */
export type LoanPaymentHint = {
    loanId: LoanId;
    loanName: string;
};

export type AttachCandidate = {
    id: JournalEntryId;
    date: string;
    description: string | null;
    otherAccountId: AccountId;
    otherAccountName: string;
    amount: number;
};

export type BankTransactionMetadataEntry = {
    key: string;
    stringValue: string | null;
    integerValue: number | null;
};

export type BankTransactionDetail = BankTransaction & {
    metadata: BankTransactionMetadataEntry[];
};

export const bankTransactionsKeys = {
    all: queryRoots.bankTransactions,
    list: (skip: number, take: number, filter: BankTransactionFilter, q: string) =>
        [...bankTransactionsKeys.all, 'list', { skip, take, filter, q }] as const,
    detail: (id: BankTransactionId) => [...bankTransactionsKeys.all, 'detail', id] as const,
    attachCandidates: (id: BankTransactionId | null, dateWindowDays: number) =>
        [...bankTransactionsKeys.all, 'attach-candidates', id, dateWindowDays] as const,
};

function toBankTransaction(wire: WireBankTransaction): BankTransaction {
    return {
        id: asBankTransactionId(wire.id),
        bankAccountId: asBankAccountId(wire.bankAccountId),
        bookingDate: wire.bookingDate,
        money: toMoney(wire.money),
        description: wire.description,
        counterpartyName: wire.counterpartyName,
        counterpartyAccountNumber: wire.counterpartyAccountNumber,
        valueDate: wire.valueDate,
        reference: wire.reference,
        mandateId: wire.mandateId,
        sepaCreditorId: wire.sepaCreditorId,
        foreignAmount: wire.foreignAmount === null ? null : Number(wire.foreignAmount),
        foreignCurrencyCode: wire.foreignCurrencyCode,
        exchangeRate: wire.exchangeRate === null ? null : Number(wire.exchangeRate),
        importerKey: wire.importerKey,
        journalEntryId: wire.journalEntryId ? asJournalEntryId(wire.journalEntryId) : null,
        dismissedAt: wire.dismissedAt,
        dismissedReason: wire.dismissedReason,
        matchingJournalEntry: wire.matchingJournalEntry
            ? toAttachHint(wire.matchingJournalEntry)
            : null,
        loanPaymentHint: wire.loanPaymentHint
            ? {
                  loanId: asLoanId(wire.loanPaymentHint.loanId),
                  loanName: wire.loanPaymentHint.loanName,
              }
            : null,
        counterSideBankAccount: wire.counterSideBankAccount
            ? toCounterSideBankAccount(wire.counterSideBankAccount)
            : null,
        suggestion: wire.suggestion ? toSuggestion(wire.suggestion) : null,
    };
}

function toSuggestion(wire: WireSuggestion): Suggestion {
    return {
        accounts: wire.accounts.map(a => ({
            accountId: asAccountId(a.accountId),
            confidence: toNumber(a.confidence),
        })),
        counterpartyId: wire.counterpartyId ? asCounterpartyId(wire.counterpartyId) : null,
        newCounterpartyName: wire.newCounterpartyName,
        prefill: wire.prefill,
        support: toNumber(wire.support),
        isSelfTransfer: wire.isSelfTransfer,
    };
}

function toCounterSideBankAccount(wire: WireCounterSideBankAccount): CounterSideBankAccount {
    return {
        id: asBankAccountId(wire.id),
        accountId: wire.accountId ? asAccountId(wire.accountId) : null,
        counterpartyId: wire.counterpartyId ? asCounterpartyId(wire.counterpartyId) : null,
    };
}

function toAttachHint(wire: WireAttachHint): AttachHint {
    return {
        id: asJournalEntryId(wire.id),
        date: wire.date,
        description: wire.description,
        otherAccountId: asAccountId(wire.otherAccountId),
        otherAccountName: wire.otherAccountName,
    };
}

function toAttachCandidate(wire: WireAttachCandidate): AttachCandidate {
    return {
        id: asJournalEntryId(wire.id),
        date: wire.date,
        description: wire.description,
        otherAccountId: asAccountId(wire.otherAccountId),
        otherAccountName: wire.otherAccountName,
        amount: Number(wire.amount),
    };
}

function toBankTransactionMetadataEntry(
    wire: WireBankTransactionMetadataEntry,
): BankTransactionMetadataEntry {
    return {
        key: wire.key,
        stringValue: wire.stringValue,
        integerValue: wire.integerValue === null ? null : Number(wire.integerValue),
    };
}

export function toBankTransactionDetail(wire: WireBankTransactionDetail): BankTransactionDetail {
    return {
        ...toBankTransaction(wire),
        metadata: wire.metadata.map(toBankTransactionMetadataEntry),
    };
}

export function useBankTransactions(
    skip: number,
    take: number,
    filter: BankTransactionFilter,
    q: string,
) {
    return useQuery({
        queryKey: bankTransactionsKeys.list(skip, take, filter, q),
        queryFn: async ({ signal }): Promise<Page<BankTransaction>> => {
            const params = new URLSearchParams({
                skip: String(skip),
                take: String(take),
                filter,
            });
            if (q !== '') {
                params.set('q', q);
            }
            const wire = await getJson<WirePagedBankTransactions>(
                `/api/bank-transactions?${params.toString()}`,
                signal,
                'load bank transactions',
            );
            return {
                items: wire.items.map(toBankTransaction),
                totalCount: Number(wire.totalCount),
            };
        },
    });
}

export function useBankTransaction(id: BankTransactionId) {
    return useQuery({
        queryKey: bankTransactionsKeys.detail(id),
        queryFn: async ({ signal }) => {
            const wire = await getJson<WireBankTransactionDetail>(
                `/api/bank-transactions/${id}`,
                signal,
                'load bank transaction',
            );
            return toBankTransactionDetail(wire);
        },
    });
}

/** Posts a categorization and returns the id of the journal entry it created. */
export async function categorizeBankTransaction(
    id: BankTransactionId,
    request: WireCategorizeRequest,
): Promise<JournalEntryId> {
    const wire = await postJson<WireJournalEntry>(
        `/api/bank-transactions/${id}/categorize`,
        request,
        'categorize bank transaction',
    );
    return asJournalEntryId(wire.id);
}

export async function dismissBankTransaction(
    id: BankTransactionId,
    reason: string,
): Promise<BankTransaction> {
    const wire = await postJson<WireBankTransaction>(
        `/api/bank-transactions/${id}/dismiss`,
        { reason },
        'dismiss bank transaction',
    );
    return toBankTransaction(wire);
}

/** Attaches the row to an existing journal entry and returns that entry's id. */
export async function attachBankTransaction(
    id: BankTransactionId,
    journalEntryId: JournalEntryId,
): Promise<JournalEntryId> {
    const wire = await postJson<WireJournalEntryDetail>(
        `/api/bank-transactions/${id}/attach`,
        { journalEntryId },
        'attach bank transaction',
    );
    return asJournalEntryId(wire.id);
}

export function useCategorizeBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (args: { id: BankTransactionId; request: WireCategorizeRequest }) =>
            categorizeBankTransaction(args.id, args.request),
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: bankTransactionsKeys.all });
            await queryClient.invalidateQueries({ queryKey: queryRoots.journalEntries });
            await queryClient.invalidateQueries({ queryKey: queryRoots.counterparties });
            await queryClient.invalidateQueries({ queryKey: queryRoots.bankAccounts });
            await queryClient.invalidateQueries({ queryKey: queryRoots.accounts });
        },
    });
}

export function useDismissBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (args: { id: BankTransactionId; reason: string }) =>
            dismissBankTransaction(args.id, args.reason),
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: bankTransactionsKeys.all });
        },
    });
}

export function useAttachBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (args: { id: BankTransactionId; journalEntryId: JournalEntryId }) =>
            attachBankTransaction(args.id, args.journalEntryId),
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: bankTransactionsKeys.all });
            await queryClient.invalidateQueries({ queryKey: queryRoots.journalEntries });
        },
    });
}

export function useDetachBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (id: BankTransactionId) => {
            const wire = await postJson<WireJournalEntryDetail>(
                `/api/bank-transactions/${id}/detach`,
                {},
                'detach bank transaction',
            );
            return asJournalEntryId(wire.id);
        },
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: bankTransactionsKeys.all });
            await queryClient.invalidateQueries({ queryKey: queryRoots.journalEntries });
        },
    });
}

export function useAttachCandidates(id: BankTransactionId | null, dateWindowDays: number) {
    return useQuery({
        queryKey: bankTransactionsKeys.attachCandidates(id, dateWindowDays),
        enabled: id !== null,
        queryFn: async ({ signal }) => {
            const wire = await getJson<WireAttachCandidate[]>(
                `/api/bank-transactions/${id}/attach-candidates?dateWindowDays=${dateWindowDays}`,
                signal,
                'load attach candidates',
            );
            return wire.map(toAttachCandidate);
        },
    });
}

export function useUndismissBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (id: BankTransactionId) => {
            const wire = await postJson<WireBankTransaction>(
                `/api/bank-transactions/${id}/undismiss`,
                {},
                'undismiss bank transaction',
            );
            return toBankTransaction(wire);
        },
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: bankTransactionsKeys.all });
        },
    });
}
