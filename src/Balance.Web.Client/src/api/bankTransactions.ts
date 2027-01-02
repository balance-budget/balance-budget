import { skipToken, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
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
import { getJson, postJson, withQuery } from '../lib/http';
import { toMoney, toNumber, type Money } from '../lib/money';
import { toPage, type Page } from '../lib/paging';
import { invalidate, LEDGER_ROOTS, queryRoots } from './queryKeys';

type WireBankTransaction = components['schemas']['BankTransactionOutput'];
type WirePagedBankTransactions = components['schemas']['PagedOutputOfBankTransactionOutput'];
type WireBankTransactionDetail = components['schemas']['BankTransactionDetailOutput'];
type WireBankTransactionMetadataEntry = components['schemas']['BankTransactionMetadataEntryOutput'];
type WireCategorizeRequest = components['schemas']['CategorizeBankTransactionRequest'];
type WireJournalEntry = components['schemas']['JournalEntryOutput'];
type WireJournalEntryDetail = components['schemas']['JournalEntryDetailOutput'];
type WireAttachMatch = components['schemas']['AttachMatchOutput'];
type WireAttachCandidate = components['schemas']['AttachCandidateOutput'];
type WireCounterSideBankAccount = components['schemas']['CounterSideBankAccountOutput'];
type WireSuggestion = components['schemas']['SuggestionOutput'];

export type BankTransactionFilter = components['schemas']['BankTransactionListFilter'];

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
    /** Entries the Attach predicate accepts, nearest date first (ADR-0044). Empty outside
     *  the Inbox. */
    attachMatches: AttachMatch[];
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

/** A journal entry the row can attach to: an Attach match, or an entry picked from the
 *  wide JE-picker. */
export type AttachMatch = {
    id: JournalEntryId;
    date: string;
    description: string | null;
    otherAccountId: AccountId;
    otherAccountName: string;
};

/** The Attach hint: the row's sole Attach match, or null with zero or several. */
export function attachHintOf(bt: Pick<BankTransaction, 'attachMatches'>): AttachMatch | null {
    return bt.attachMatches.length === 1 ? (bt.attachMatches[0] ?? null) : null;
}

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
    page: (skip: number, take: number, filter: BankTransactionFilter, q: string) =>
        [...bankTransactionsKeys.all, 'page', { skip, take, filter, q }] as const,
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
        foreignAmount: wire.foreignAmount === null ? null : toNumber(wire.foreignAmount),
        foreignCurrencyCode: wire.foreignCurrencyCode,
        exchangeRate: wire.exchangeRate === null ? null : toNumber(wire.exchangeRate),
        importerKey: wire.importerKey,
        journalEntryId: wire.journalEntryId ? asJournalEntryId(wire.journalEntryId) : null,
        dismissedAt: wire.dismissedAt,
        dismissedReason: wire.dismissedReason,
        attachMatches: (wire.attachMatches ?? []).map(toAttachMatch),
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

function toAttachMatch(wire: WireAttachMatch): AttachMatch {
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
        amount: toNumber(wire.amount),
    };
}

function toBankTransactionMetadataEntry(
    wire: WireBankTransactionMetadataEntry,
): BankTransactionMetadataEntry {
    return {
        key: wire.key,
        stringValue: wire.stringValue,
        integerValue: wire.integerValue === null ? null : toNumber(wire.integerValue),
    };
}

export function toBankTransactionDetail(wire: WireBankTransactionDetail): BankTransactionDetail {
    return {
        ...toBankTransaction(wire),
        metadata: wire.metadata.map(toBankTransactionMetadataEntry),
    };
}

export function useBankTransactionsPage(
    skip: number,
    take: number,
    filter: BankTransactionFilter,
    q: string,
) {
    return useQuery({
        queryKey: bankTransactionsKeys.page(skip, take, filter, q),
        // Keep the current rows while paging or searching, but not across filters:
        // the Inbox renders an editor and the other filters a read-only list.
        placeholderData: (previous: Page<BankTransaction> | undefined, previousQuery) =>
            previousQuery?.queryKey[2].filter === filter ? previous : undefined,
        queryFn: async ({ signal }): Promise<Page<BankTransaction>> => {
            const wire = await getJson<WirePagedBankTransactions>(
                withQuery('/api/bank-transactions', { skip, take, filter, q }),
                signal,
                'load bank transactions',
            );
            return toPage(wire, toBankTransaction);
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
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
    });
}

export function useDismissBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (args: { id: BankTransactionId; reason: string }) =>
            dismissBankTransaction(args.id, args.reason),
        onSuccess: () => invalidate(queryClient, ['bankTransactions']),
    });
}

export function useAttachBankTransaction() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (args: { id: BankTransactionId; journalEntryId: JournalEntryId }) =>
            attachBankTransaction(args.id, args.journalEntryId),
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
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
        onSuccess: () => invalidate(queryClient, LEDGER_ROOTS),
    });
}

export function useAttachCandidates(id: BankTransactionId | null, dateWindowDays: number) {
    return useQuery({
        queryKey: bankTransactionsKeys.attachCandidates(id, dateWindowDays),
        queryFn:
            id === null
                ? skipToken
                : async ({ signal }) => {
                      const wire = await getJson<WireAttachCandidate[]>(
                          withQuery(`/api/bank-transactions/${id}/attach-candidates`, {
                              dateWindowDays,
                          }),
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
        onSuccess: () => invalidate(queryClient, ['bankTransactions']),
    });
}
