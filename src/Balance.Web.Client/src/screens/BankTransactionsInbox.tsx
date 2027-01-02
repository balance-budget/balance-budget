import { memo, useMemo, useState, type ReactNode } from 'react';
import type { MessageDescriptor } from '@lingui/core';
import { msg, plural } from '@lingui/core/macro';
import { Plural, Trans, useLingui } from '@lingui/react/macro';
import { useAccounts } from '../api/accounts';
import {
    formatBankAccountIdentifier,
    formatBankAccountLabel,
    useBankAccounts,
    type BankAccount,
} from '../api/bankAccounts';
import {
    attachHintOf,
    BANK_TRANSACTION_FILTERS,
    useBankTransactionsPage,
    useDismissBankTransaction,
    useUndismissBankTransaction,
    type AttachMatch,
    type BankTransaction,
    type BankTransactionFilter,
    type Suggestion,
} from '../api/bankTransactions';
import { useCounterparties } from '../api/counterparties';
import { useCurrencyCatalog, type CurrencyCatalog } from '../api/currencies';
import { AccountSelect } from '../components/AccountSelect';
import {
    AttachEntryPickerModal,
    AttachMatchChips,
    AttachMatchLabel,
} from '../components/AttachEntryPicker';
import { SuggestedAccountChips } from '../components/SuggestedAccountChips';
import { ChoiceChip, ChoiceChipLink, ChosenChip } from '../components/ChoiceChip';
import { CounterpartySelect } from '../components/CounterpartySelect';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ErrorState } from '../components/ErrorState';
import { FormErrorBanner } from '../components/FormErrorBanner';
import { Icon } from '../components/Icon';
import { Button as AriaButton, Form, Link as AriaLink } from 'react-aria-components';
import { Button, ButtonLink } from '../components/ui/Button';
import { CollectionSelectionCheckbox } from '../components/ui/collectionSelection';
import { GridList, GridListItem } from '../components/ui/GridList';
import { Modal, ModalFooter } from '../components/ui/Modal';
import { Checkbox } from '../components/ui/Checkbox';
import { TooltipHint } from '../components/ui/Tooltip';
import { TextField } from '../components/ui/TextField';
import { SearchField } from '../components/ui/SearchField';
import { selectedKey } from '../components/ui/selection';
import { Pagination } from '../components/Pagination';
import { Panel, SectionHead } from '../components/Panel';
import { Skeleton } from '../components/Skeleton';
import { useToast } from '../components/ui/Toast';
import { cx } from '../lib/cx';
import { formatTableDate } from '../lib/dates';
import { type AccountId } from '../lib/domain';
import { handleFormError } from '../lib/formErrors';
import { formatMoney } from '../lib/money';
import { useDebouncedValue } from '../lib/useDebouncedValue';
import {
    emptyDraft,
    isPristine,
    rowSlot,
    rowStatus,
    suggestedAccountPatch,
    type RowDraft,
    type RowStatus,
} from './bankTransactionsInbox.state';
import { useInboxEditor, type ActionBarProps } from './bankTransactionsInbox.hooks';
import { bankAccountTypeIcon } from '../lib/visualHints';
import { ToggleButton, ToggleButtonGroup } from '../components/ui/ToggleButtonGroup';
import { EmptyState } from '../components/EmptyState';
import { BANK_TRANSACTION_FILTER_LABELS } from '../i18n/labels';

const PAGE_SIZE = 50;

const IN_ROW_FOCUS = 'outline-none focus-visible:ring-1 focus-visible:ring-brand-primary';

const SUBTITLES: Record<BankTransactionFilter, MessageDescriptor> = {
    Inbox: msg`Bank rows waiting for a journal entry. Pick Counterparty and Account inline; Save all when you’re happy.`,
    Matched: msg`Bank rows that have been categorized into a journal entry.`,
    Dismissed: msg`Bank rows you marked as not needing a journal entry.`,
    All: msg`Every imported bank row, regardless of state.`,
};

const EMPTY_TITLES: Record<BankTransactionFilter, MessageDescriptor> = {
    Inbox: msg`You're caught up.`,
    Matched: msg`Nothing categorized yet.`,
    Dismissed: msg`Nothing dismissed.`,
    All: msg`No bank transactions yet.`,
};

const EMPTY_HINTS: Record<BankTransactionFilter, MessageDescriptor> = {
    Inbox: msg`Imported rows that need categorizing will appear here.`,
    Matched: msg`Categorize an inbox row to see it here.`,
    Dismissed: msg`Dismissed rows live here for audit.`,
    All: msg`Import a bank statement from Bank imports to get started.`,
};

type Props = {
    page: number;
    filter: BankTransactionFilter;
    q: string;
    onFilterChange: (filter: BankTransactionFilter) => void;
    onSearchChange: (q: string) => void;
};

export function BankTransactionsInbox({ page, filter, q, onFilterChange, onSearchChange }: Props) {
    const { t, i18n } = useLingui();
    const skip = (page - 1) * PAGE_SIZE;
    const debouncedQ = useDebouncedValue(q, 200);
    const query = useBankTransactionsPage(skip, PAGE_SIZE, filter, debouncedQ);
    const catalog = useCurrencyCatalog();
    const [dismissing, setDismissing] = useState<BankTransaction | null>(null);

    return (
        <>
            <Panel>
                <SectionHead subtitle={i18n._(SUBTITLES[filter])} />
                <div className="flex flex-col gap-3 mb-4">
                    <FilterChips value={filter} onChange={onFilterChange} />
                    <SearchField
                        aria-label={t`Search bank transactions`}
                        value={q}
                        onChange={onSearchChange}
                        placeholder={t`Search description or counterparty…`}
                    />
                </div>
                <Body
                    query={query}
                    catalog={catalog}
                    filter={filter}
                    page={page}
                    search={debouncedQ}
                    onDismiss={setDismissing}
                />
            </Panel>

            {dismissing && (
                <DismissDialog
                    bankTransaction={dismissing}
                    onClose={() => {
                        setDismissing(null);
                    }}
                />
            )}
        </>
    );
}

function FilterChips({
    value,
    onChange,
}: {
    value: BankTransactionFilter;
    onChange: (filter: BankTransactionFilter) => void;
}) {
    const { t, i18n } = useLingui();
    return (
        <ToggleButtonGroup
            aria-label={t`Filter`}
            disallowEmptySelection
            selectedKeys={[value]}
            onSelectionChange={keys => {
                const next = selectedKey(keys);
                if (next !== undefined) onChange(next as BankTransactionFilter);
            }}
        >
            {BANK_TRANSACTION_FILTERS.map(filter => (
                <ToggleButton key={filter} id={filter}>
                    {i18n._(BANK_TRANSACTION_FILTER_LABELS[filter])}
                </ToggleButton>
            ))}
        </ToggleButtonGroup>
    );
}

function Body({
    query,
    catalog,
    filter,
    page,
    search,
    onDismiss,
}: {
    query: ReturnType<typeof useBankTransactionsPage>;
    catalog: CurrencyCatalog;
    filter: BankTransactionFilter;
    page: number;
    search: string;
    onDismiss: (bt: BankTransaction) => void;
}) {
    const { t, i18n } = useLingui();
    if (query.isPending) {
        return (
            <div className="flex flex-col gap-2">
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
            </div>
        );
    }

    if (query.isError) {
        return (
            <ErrorState
                message={t`Couldn't load bank transactions.`}
                onRetry={() => void query.refetch()}
            />
        );
    }

    if (query.data.items.length === 0 && search !== '') {
        return (
            <div className="py-8 text-center text-sm text-fg-2">
                <Trans>No matches for “{search}”.</Trans>
            </div>
        );
    }

    if (query.data.items.length === 0 && page === 1) {
        return (
            <EmptyState title={i18n._(EMPTY_TITLES[filter])} hint={i18n._(EMPTY_HINTS[filter])} />
        );
    }

    if (filter === 'Inbox') {
        return (
            <InboxEditor
                bankTransactions={query.data.items}
                totalCount={query.data.totalCount}
                catalog={catalog}
                page={page}
                onDismiss={onDismiss}
            />
        );
    }

    return (
        <ReadOnlyList
            bankTransactions={query.data.items}
            totalCount={query.data.totalCount}
            catalog={catalog}
            page={page}
            onDismiss={onDismiss}
        />
    );
}

function ReadOnlyList({
    bankTransactions,
    totalCount,
    catalog,
    page,
    onDismiss,
}: {
    bankTransactions: BankTransaction[];
    totalCount: number;
    catalog: CurrencyCatalog;
    page: number;
    onDismiss: (bt: BankTransaction) => void;
}) {
    const bankAccountsById = useBankAccountsById();
    return (
        <div className="flex flex-col">
            <div className="hidden lg:grid grid-cols-[100px_1fr_minmax(180px,1.2fr)_140px_minmax(180px,200px)] gap-3 px-2 pb-2 text-xs text-fg-3 uppercase tracking-wider border-b border-border-soft">
                <span>
                    <Trans>Date</Trans>
                </span>
                <span>
                    <Trans>Description</Trans>
                </span>
                <span>
                    <Trans>Counterparty</Trans>
                </span>
                <span className="text-right">
                    <Trans>Amount</Trans>
                </span>
                <span className="text-right">
                    <Trans>Actions</Trans>
                </span>
            </div>
            {bankTransactions.map(bt => (
                <ReadOnlyRow
                    key={bt.id}
                    bankTransaction={bt}
                    bankAccount={bankAccountsById.get(bt.bankAccountId) ?? null}
                    catalog={catalog}
                    onDismiss={onDismiss}
                />
            ))}
            <Pagination page={page} pageSize={PAGE_SIZE} totalCount={totalCount} />
        </div>
    );
}

function useBankAccountsById(): ReadonlyMap<string, BankAccount> {
    const { data } = useBankAccounts();
    return useMemo(() => new Map((data ?? []).map(ba => [ba.id, ba])), [data]);
}

function ReadOnlyRow({
    bankTransaction,
    bankAccount,
    catalog,
    onDismiss,
}: {
    bankTransaction: BankTransaction;
    bankAccount: BankAccount | null;
    catalog: CurrencyCatalog;
    onDismiss: (bt: BankTransaction) => void;
}) {
    return (
        <div className="border-b border-border-soft last:border-b-0">
            <div className="hidden lg:grid grid-cols-[100px_1fr_minmax(180px,1.2fr)_140px_minmax(180px,200px)] gap-3 items-center px-2 py-2">
                <span className="text-xs text-fg-3 tabular-nums">
                    {formatTableDate(bankTransaction.bookingDate)}
                </span>
                <div className="min-w-0 flex flex-col leading-tight">
                    <span className="text-sm text-fg-1 truncate">
                        {bankTransaction.description}
                    </span>
                    <ReferenceLine reference={bankTransaction.reference} />
                    <SourceBankAccountLine bankAccount={bankAccount} />
                    <StateChip bankTransaction={bankTransaction} />
                    <ProposalLine bankTransaction={bankTransaction} />
                </div>
                <CounterpartyCell bankTransaction={bankTransaction} />
                <AmountCell bankTransaction={bankTransaction} catalog={catalog} />
                <ReadOnlyActions bankTransaction={bankTransaction} onDismiss={onDismiss} />
            </div>
            <div className="lg:hidden flex flex-col gap-1 px-2 py-3">
                <div className="flex items-center justify-between gap-3">
                    <span className="text-xs text-fg-3 tabular-nums">
                        {formatTableDate(bankTransaction.bookingDate)}
                    </span>
                    <AmountCell bankTransaction={bankTransaction} catalog={catalog} />
                </div>
                <span className="text-sm text-fg-1 truncate">{bankTransaction.description}</span>
                <ReferenceLine reference={bankTransaction.reference} />
                <SourceBankAccountLine bankAccount={bankAccount} />
                <CounterpartyCell bankTransaction={bankTransaction} />
                <StateChip bankTransaction={bankTransaction} />
                <ProposalLine bankTransaction={bankTransaction} />
                <div className="pt-1">
                    <ReadOnlyActions bankTransaction={bankTransaction} onDismiss={onDismiss} />
                </div>
            </div>
        </div>
    );
}

function StateChip({ bankTransaction }: { bankTransaction: BankTransaction }) {
    if (bankTransaction.journalEntryId) {
        return (
            <span className="text-xs text-success tabular-nums">
                <Trans>Categorized</Trans>
            </span>
        );
    }
    if (bankTransaction.dismissedAt) {
        const reason = bankTransaction.dismissedReason ?? '';
        return (
            <span className="text-xs text-fg-3 tabular-nums truncate">
                <Trans>Dismissed</Trans>
                {reason ? ` · ${reason}` : ''}
            </span>
        );
    }
    return null;
}

/** The Inbox row's proposed exit as read-only text (ADR-0044). */
function ProposalLine({ bankTransaction }: { bankTransaction: BankTransaction }) {
    const matches = bankTransaction.attachMatches;
    const hint = attachHintOf(bankTransaction);
    if (hint !== null) {
        return (
            <span className="text-xs text-brand-primary inline-flex items-center gap-1 min-w-0">
                <Icon name="link" size={11} strokeWidth={2} className="shrink-0" />
                <span className="shrink-0">
                    <Trans>Matches</Trans>
                </span>
                <AttachMatchLabel match={hint} />
            </span>
        );
    }
    if (matches.length > 1) {
        return (
            <span className="text-xs text-brand-primary inline-flex items-center gap-1">
                <Icon name="link" size={11} strokeWidth={2} className="shrink-0" />
                <Plural value={matches.length} one="Matches # entry" other="Matches # entries" />
            </span>
        );
    }
    if (bankTransaction.loanPaymentHint) {
        const loanName = bankTransaction.loanPaymentHint.loanName;
        return (
            <span className="text-xs text-brand-primary inline-flex items-center gap-1 min-w-0">
                <Icon name="landmark" size={11} strokeWidth={2} className="shrink-0" />
                <span className="truncate">
                    <Trans>Loan payment · {loanName}</Trans>
                </span>
            </span>
        );
    }
    return null;
}

function CounterpartyCell({ bankTransaction }: { bankTransaction: BankTransaction }) {
    const name = bankTransaction.counterpartyName;
    const accountNumber = bankTransaction.counterpartyAccountNumber;
    if (!name && !accountNumber) {
        return <span className="text-xs text-fg-3">—</span>;
    }
    return (
        <div className="min-w-0 flex flex-col leading-tight">
            <span className="text-xs text-fg-2 truncate" title={name ?? undefined}>
                {name ?? '—'}
            </span>
            {accountNumber && (
                <span className="text-xs text-fg-3 truncate tabular-nums" title={accountNumber}>
                    {accountNumber}
                </span>
            )}
        </div>
    );
}

/** The bank-supplied payment reference, rendered as a muted sub-line under the
 *  description. Truncates to one line with the full value in a hover tooltip —
 *  bank references can be long, structured SEPA blobs. */
function ReferenceLine({ reference }: { reference: string | null }) {
    if (!reference) return null;
    return (
        <span className="text-xs text-fg-3 truncate" title={reference}>
            <Trans>Ref: {reference}</Trans>
        </span>
    );
}

/** The own bank account a row was imported from, as a muted sub-line. */
function SourceBankAccountLine({ bankAccount }: { bankAccount: BankAccount | null }) {
    const { t } = useLingui();
    if (!bankAccount) return null;
    const name = formatBankAccountLabel(bankAccount);
    const identifier = formatBankAccountIdentifier(bankAccount);
    const label = identifier && identifier !== name ? `${name} · ${identifier}` : name;
    return (
        <span
            className="text-xs text-fg-3 inline-flex items-center gap-1 min-w-0"
            title={t`Imported from ${label}`}
        >
            <Icon
                name={bankAccountTypeIcon(bankAccount.type)}
                size={11}
                strokeWidth={2}
                className="shrink-0"
                aria-label={t`Imported from`}
            />
            <span className="truncate tabular-nums">{label}</span>
        </span>
    );
}

function AmountCell({
    bankTransaction,
    catalog,
}: {
    bankTransaction: BankTransaction;
    catalog: CurrencyCatalog;
}) {
    const money = bankTransaction.money;
    const color = money.amount < 0 ? 'text-danger' : 'text-success';
    return (
        <span className={cx('font-mono text-sm tabular-nums text-right', color)}>
            {formatMoney(money.amount, money.currencyCode, catalog, { sign: true })}
        </span>
    );
}

function ReadOnlyActions({
    bankTransaction,
    onDismiss,
}: {
    bankTransaction: BankTransaction;
    onDismiss: (bt: BankTransaction) => void;
}) {
    const { t } = useLingui();
    if (bankTransaction.journalEntryId) {
        return (
            <div className="flex items-center justify-end">
                <ButtonLink
                    variant="ghost"
                    href={{ to: '/journal/$id', params: { id: bankTransaction.journalEntryId } }}
                >
                    <Icon name="book-open" size={14} strokeWidth={2} />
                    <Trans>View journal entry</Trans>
                </ButtonLink>
            </div>
        );
    }
    if (bankTransaction.dismissedAt) {
        return <UndismissButton bankTransaction={bankTransaction} />;
    }
    return (
        <div className="flex items-center justify-end gap-1">
            <ButtonLink
                variant="ghost"
                href={{
                    to: '/bank-transactions/$id/categorize',
                    params: { id: bankTransaction.id },
                }}
            >
                <Icon name="check-circle" size={14} strokeWidth={2} />
                <Trans>Categorize</Trans>
            </ButtonLink>
            <Button
                variant="ghost"
                onPress={() => {
                    onDismiss(bankTransaction);
                }}
                aria-label={t`Dismiss`}
            >
                <Icon name="x" size={14} strokeWidth={2} />
                <Trans>Dismiss</Trans>
            </Button>
        </div>
    );
}

// ─────────────────────────────────────────────────────────────────────────────
// Inbox editor: per-row draft buffer, top Save-all bar, navigation guard.
// ─────────────────────────────────────────────────────────────────────────────

function InboxEditor({
    bankTransactions,
    totalCount,
    catalog,
    page,
    onDismiss,
}: {
    bankTransactions: BankTransaction[];
    totalCount: number;
    catalog: CurrencyCatalog;
    page: number;
    onDismiss: (bt: BankTransaction) => void;
}) {
    const { t } = useLingui();
    const accounts = useAccounts();
    const counterparties = useCounterparties();
    const bankAccounts = useBankAccounts();

    if (accounts.isPending || counterparties.isPending || bankAccounts.isPending) {
        return (
            <div className="flex flex-col gap-2">
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-10 w-full" />
            </div>
        );
    }
    if (accounts.isError) {
        return (
            <ErrorState
                message={t`Couldn't load accounts.`}
                onRetry={() => void accounts.refetch()}
            />
        );
    }
    if (counterparties.isError) {
        return (
            <ErrorState
                message={t`Couldn't load counterparties.`}
                onRetry={() => void counterparties.refetch()}
            />
        );
    }
    if (bankAccounts.isError) {
        return (
            <ErrorState
                message={t`Couldn't load bank accounts.`}
                onRetry={() => void bankAccounts.refetch()}
            />
        );
    }

    return (
        <InboxEditorReady
            bankTransactions={bankTransactions}
            totalCount={totalCount}
            bankAccounts={bankAccounts.data}
            catalog={catalog}
            page={page}
            onDismiss={onDismiss}
        />
    );
}

function InboxEditorReady({
    bankTransactions,
    totalCount,
    bankAccounts,
    catalog,
    page,
    onDismiss,
}: {
    bankTransactions: BankTransaction[];
    totalCount: number;
    bankAccounts: BankAccount[];
    catalog: CurrencyCatalog;
    page: number;
    onDismiss: (bt: BankTransaction) => void;
}) {
    const { t } = useLingui();
    const {
        actionBarProps,
        visibleBts,
        visibleIds,
        selection,
        saving,
        prefillByBt,
        overrides,
        dismissDrafts,
        rowErrors,
        deferredIds,
        bankAccountsById,
        dirtyCount,
        dismissTargets,
        openDismiss,
        closeDismiss,
        discardOpen,
        setDiscardOpen,
        blocker,
        patchDraft,
        resetRow,
        onSelectionChange,
        onToggleSelectAll,
        stageDismiss,
        discardAll,
    } = useInboxEditor({ bankTransactions, bankAccounts });

    const ownAccountIds = useMemo(
        () => new Set(bankAccounts.map(ba => ba.accountId).filter(id => id !== null)),
        [bankAccounts],
    );
    const allSelected = visibleIds.length > 0 && visibleIds.every(id => selection.has(id));
    const someSelected = !allSelected && visibleIds.some(id => selection.has(id));

    return (
        <div className="flex flex-col">
            <ActionBar {...actionBarProps} />
            <div className="hidden lg:flex flex-col">
                <div className="grid grid-cols-[28px_88px_1fr_minmax(180px,1.4fr)_minmax(180px,1.4fr)_120px_120px] gap-3 px-2 pb-2 text-xs text-fg-3 uppercase tracking-wider border-b border-border-soft">
                    <Checkbox
                        aria-label={t`Select all visible rows`}
                        isSelected={allSelected}
                        isIndeterminate={someSelected}
                        isDisabled={saving || visibleIds.length === 0}
                        onChange={onToggleSelectAll}
                    />
                    <span>
                        <Trans>Date</Trans>
                    </span>
                    <span>
                        <Trans>Description</Trans>
                    </span>
                    <span>
                        <Trans>Counterparty</Trans>
                    </span>
                    <span>
                        <Trans>Account</Trans>
                    </span>
                    <span className="text-right">
                        <Trans>Amount</Trans>
                    </span>
                    <span className="text-right">
                        <Trans>Actions</Trans>
                    </span>
                </div>
                <GridList
                    aria-label={t`Bank transactions`}
                    variant="flat"
                    // Rows embed ComboBoxes; with the default arrow-key behavior the
                    // grid would swallow Up/Down (and typing) as row navigation, so the
                    // combobox listbox never sees them. Tab navigation moves focus in and
                    // out of a row instead, leaving arrow keys to the focused control.
                    keyboardNavigationBehavior="tab"
                    selectionMode="multiple"
                    selectedKeys={selection}
                    onSelectionChange={onSelectionChange}
                    items={visibleBts}
                    // RAC caches rendered rows by item reference; the bank-transaction
                    // objects are stable across edits, so the per-row draft/error state
                    // would go stale without invalidating the cache here. Every row is
                    // re-rendered on invalidation; the memoized InboxRow bails out for
                    // the rows whose own props didn't change.
                    dependencies={[
                        prefillByBt,
                        overrides,
                        dismissDrafts,
                        rowErrors,
                        deferredIds,
                        saving,
                    ]}
                >
                    {bt => (
                        <InboxRow
                            bankTransaction={bt}
                            bankAccount={bankAccountsById.get(bt.bankAccountId) ?? null}
                            prefill={prefillByBt.get(bt.id) ?? EMPTY_DRAFT}
                            override={overrides.get(bt.id)}
                            dismissDraft={dismissDrafts.get(bt.id) ?? null}
                            error={rowErrors.get(bt.id) ?? null}
                            deferred={deferredIds.has(bt.id)}
                            ownAccountIds={ownAccountIds}
                            catalog={catalog}
                            saving={saving}
                            onPatch={patchDraft}
                            onReset={resetRow}
                            onDismiss={openDismiss}
                        />
                    )}
                </GridList>
            </div>
            <div className="lg:hidden flex flex-col">
                {visibleBts.map(bt => (
                    <ReadOnlyRow
                        key={bt.id}
                        bankTransaction={bt}
                        bankAccount={bankAccountsById.get(bt.bankAccountId) ?? null}
                        catalog={catalog}
                        onDismiss={onDismiss}
                    />
                ))}
            </div>
            <Pagination page={page} pageSize={PAGE_SIZE} totalCount={totalCount} />

            {dismissTargets !== null && (
                <StageDismissDialog
                    count={dismissTargets.length}
                    onClose={closeDismiss}
                    onConfirm={stageDismiss}
                />
            )}

            <ConfirmDialog
                open={discardOpen}
                onClose={() => {
                    setDiscardOpen(false);
                }}
                onConfirm={() => {
                    discardAll();
                    setDiscardOpen(false);
                }}
                title={t`Discard unsaved drafts?`}
                message={
                    dirtyCount > 0
                        ? t`Reset all ${dirtyCount.toString()} unsaved drafts back to the server-suggested values.`
                        : undefined
                }
                confirmLabel={t`Discard`}
                variant="destructive"
            />

            {blocker.status === 'blocked' && (
                <ConfirmDialog
                    open
                    onClose={() => {
                        blocker.reset();
                    }}
                    onConfirm={() => {
                        blocker.proceed();
                    }}
                    title={t`Leave with unsaved drafts?`}
                    message={t`You have ${plural(dirtyCount, {
                        one: '# unsaved draft',
                        other: '# unsaved drafts',
                    })}. Leaving will discard them.`}
                    confirmLabel={t`Leave`}
                    variant="destructive"
                />
            )}
        </div>
    );
}

/**
 * Combined selection-actions + save-controls bar, rendered inline above the
 * inbox list. Selection row shows when there are selected rows; save row
 * shows when there are unsaved drafts or a save is in flight. Either or both
 * may render, with a divider between.
 *
 * Picker values (`bulkCounterparty`, `bulkAccountId`) are owned by the parent
 * so they survive Apply, Clear, and pagination — re-applying the same
 * counterparty + account across multiple pages of similar rows is the common
 * categorization flow.
 */
function ActionBar({
    selectionCount,
    selectedCurrencies,
    bulkCounterparty,
    bulkAccountId,
    bulkCurrency,
    excludeAccountIds,
    saving,
    progress,
    dirtyCount,
    readyCount,
    onBulkCounterpartyChange,
    onBulkAccountIdChange,
    onApply,
    skippedCount,
    prefilledCount,
    confirmCount,
    onConfirm,
    onBulkDismiss,
    onClearSelection,
    onSave,
    onDiscard,
}: ActionBarProps) {
    const { t } = useLingui();
    const showSelection = selectionCount > 0;
    const showSave = dirtyCount > 0 || saving;
    const showPrefilled = prefilledCount > 0 && !saving;

    const mixedCurrency = selectedCurrencies.length > 1;
    const accountDisabled = saving || mixedCurrency;
    const canApply = !saving && (bulkCounterparty !== null || bulkAccountId !== null);

    if (!showSelection && !showSave && !showPrefilled) return null;

    return (
        <div className="hidden lg:block mb-3 rounded-lg bg-brand-primary-soft border border-brand-primary/30">
            {showSelection && (
                <div className="px-3 py-2">
                    <div className="flex flex-wrap items-center gap-3">
                        <span className="text-xs font-medium text-fg-1">
                            <Trans>{selectionCount.toString()} selected</Trans>
                        </span>
                        <div className="min-w-[180px] flex-1 max-w-[260px]">
                            <CounterpartySelect
                                value={
                                    bulkCounterparty?.kind === 'existing'
                                        ? bulkCounterparty.counterpartyId
                                        : null
                                }
                                pendingName={
                                    bulkCounterparty?.kind === 'new' ? bulkCounterparty.name : ''
                                }
                                onChange={id => {
                                    onBulkCounterpartyChange({
                                        kind: 'existing',
                                        counterpartyId: id,
                                    });
                                }}
                                onClear={() => {
                                    onBulkCounterpartyChange({
                                        kind: 'existing',
                                        counterpartyId: null,
                                    });
                                }}
                                onCreate={typed => {
                                    onBulkCounterpartyChange({ kind: 'new', name: typed });
                                }}
                                noneLabel={t`── None (self-transfer)`}
                                placeholder={t`Counterparty…`}
                                isDisabled={saving}
                                aria-label={t`Bulk counterparty`}
                            />
                        </div>
                        <div className="min-w-[180px] flex-1 max-w-[260px]">
                            <AccountSelect
                                value={bulkAccountId}
                                onChange={id => {
                                    onBulkAccountIdChange(id);
                                }}
                                postableOnly
                                currencyCode={bulkCurrency ?? undefined}
                                exclude={[...excludeAccountIds]}
                                placeholder={
                                    mixedCurrency ? t`Account (mixed currencies)` : t`Account…`
                                }
                                isDisabled={accountDisabled}
                                aria-label={t`Bulk account`}
                            />
                        </div>
                        <Button variant="primary" onPress={onApply} isDisabled={!canApply}>
                            <Trans>Apply to {selectionCount.toString()} selected</Trans>
                        </Button>
                        <Button variant="secondary" onPress={onBulkDismiss} isDisabled={saving}>
                            <Trans>Dismiss with reason…</Trans>
                        </Button>
                        <Button variant="ghost" onPress={onClearSelection} isDisabled={saving}>
                            <Trans>Clear</Trans>
                        </Button>
                    </div>
                    {mixedCurrency && (
                        <p className="mt-1 text-xs text-fg-3">
                            <Trans>
                                Selected rows span {selectedCurrencies.join(' + ')}. Account
                                can&apos;t be bulk-applied.
                            </Trans>
                        </p>
                    )}
                    {skippedCount > 0 && (
                        <p className="mt-1 text-xs text-fg-3">
                            <Plural
                                value={skippedCount}
                                one="# skipped: it matches an existing entry."
                                other="# skipped: they match an existing entry."
                            />
                        </p>
                    )}
                </div>
            )}
            {showPrefilled && (
                <>
                    {showSelection && <div className="border-t border-border-soft" />}
                    <div className="flex items-center justify-between gap-3 px-3 py-2">
                        <span className="text-xs text-fg-2">
                            <Plural
                                value={prefilledCount}
                                one="# row filled in for you"
                                other="# rows filled in for you"
                            />
                        </span>
                        <Button onPress={onConfirm} isDisabled={confirmCount === 0}>
                            <Trans>Confirm {confirmCount.toString()}</Trans>
                        </Button>
                    </div>
                </>
            )}
            {(showSelection || showPrefilled) && showSave && (
                <div className="border-t border-border-soft" />
            )}
            {showSave && (
                <div className="flex items-center justify-between gap-3 px-3 py-2">
                    <div className="flex items-center gap-3 text-xs text-fg-2">
                        {saving && progress ? (
                            <span className="tabular-nums">
                                <Trans>
                                    Saving {progress.done.toString()}/{progress.total.toString()}…
                                </Trans>
                            </span>
                        ) : (
                            <span>
                                <Trans>
                                    {dirtyCount.toString()} unsaved · {readyCount.toString()} ready
                                </Trans>
                            </span>
                        )}
                    </div>
                    <div className="flex items-center gap-2">
                        <Button variant="ghost" onPress={onDiscard} isDisabled={saving}>
                            <Trans>Discard</Trans>
                        </Button>
                        <Button
                            variant="primary"
                            onPress={onSave}
                            isDisabled={saving || readyCount === 0}
                        >
                            {saving ? (
                                t`Saving…`
                            ) : (
                                <Plural value={readyCount} one="Save # row" other="Save # rows" />
                            )}
                        </Button>
                    </div>
                </div>
            )}
        </div>
    );
}

const EMPTY_DRAFT = emptyDraft();

/**
 * Memoized because every row holds two pickers whose option lists span all
 * accounts and counterparties: re-rendering the whole page on each edit makes
 * the inbox slower the more rows it shows. Props are kept referentially stable
 * (per-row override entries, id-taking callbacks) so only the edited row renders.
 */
const InboxRow = memo(function InboxRow({
    bankTransaction,
    bankAccount,
    prefill,
    override,
    dismissDraft,
    error,
    deferred,
    ownAccountIds,
    catalog,
    saving,
    onPatch,
    onReset,
    onDismiss,
}: {
    bankTransaction: BankTransaction;
    bankAccount: BankAccount | null;
    prefill: RowDraft;
    override: Partial<RowDraft> | undefined;
    dismissDraft: string | null;
    error: string | null;
    deferred: boolean;
    ownAccountIds: ReadonlySet<AccountId>;
    catalog: CurrencyCatalog;
    saving: boolean;
    onPatch: (id: BankTransaction['id'], patch: Partial<RowDraft>) => void;
    onReset: (id: BankTransaction['id']) => void;
    onDismiss: (ids: BankTransaction['id'][]) => void;
}) {
    const { t } = useLingui();
    const [pickerOpen, setPickerOpen] = useState(false);
    const draft = useMemo(() => ({ ...prefill, ...override }), [prefill, override]);
    const status = rowStatus(draft, deferred);
    const slot = rowSlot(bankTransaction, draft, deferred);
    const willDismiss = dismissDraft !== null;
    const pristine = !willDismiss && (override === undefined || isPristine(draft, prefill));
    const patchRow = (patch: Partial<RowDraft>) => {
        onPatch(bankTransaction.id, patch);
    };
    const suggestion = bankTransaction.suggestion;
    const counterpartyNames = useCounterpartyNames();
    const suggestionPrefix = (s: Suggestion): string | null => {
        if (s.counterpartyId !== null) return counterpartyNames.get(s.counterpartyId) ?? null;
        if (s.newCounterpartyName !== null) return t`New: ${s.newCounterpartyName}`;
        return null;
    };
    const loanName = bankTransaction.loanPaymentHint?.loanName ?? '';
    const isHint =
        draft.attachTo !== null && draft.attachTo.id === attachHintOf(bankTransaction)?.id;
    const matched = pristine && prefill.attachTo !== null;
    const suggested = pristine && prefill.accountId !== null && suggestion !== null;

    return (
        <GridListItem
            id={bankTransaction.id}
            variant="flat"
            textValue={bankTransaction.description}
            className="grid grid-cols-[28px_88px_1fr_minmax(180px,1.4fr)_minmax(180px,1.4fr)_120px_120px] gap-3 items-start px-2 py-2"
        >
            <div className="pt-2">
                <CollectionSelectionCheckbox />
            </div>
            <div className="flex flex-col leading-tight pt-2">
                <span className="text-xs text-fg-3 tabular-nums">
                    {formatTableDate(bankTransaction.bookingDate)}
                </span>
                {willDismiss ? (
                    <WillDismissIndicator />
                ) : matched ? (
                    <MatchedIndicator />
                ) : suggested ? (
                    <SuggestedIndicator suggestion={suggestion} />
                ) : (
                    <StatusIndicator status={status} />
                )}
            </div>
            <div className="min-w-0 flex flex-col leading-tight pt-2">
                <span className="text-sm text-fg-1 truncate" title={bankTransaction.description}>
                    {bankTransaction.description}
                </span>
                {bankTransaction.counterpartyName && (
                    <span
                        className="text-xs text-fg-3 truncate"
                        title={bankTransaction.counterpartyName}
                    >
                        {bankTransaction.counterpartyName}
                    </span>
                )}
                {bankTransaction.counterpartyAccountNumber && (
                    <span
                        className="text-xs text-fg-3 truncate tabular-nums"
                        title={bankTransaction.counterpartyAccountNumber}
                    >
                        {bankTransaction.counterpartyAccountNumber}
                    </span>
                )}
                <ReferenceLine reference={bankTransaction.reference} />
                <SourceBankAccountLine bankAccount={bankAccount} />
                {dismissDraft !== null && (
                    <span className="text-xs text-warning mt-1 truncate">
                        <Trans>Reason: {dismissDraft}</Trans>
                    </span>
                )}
                {error && <span className="text-xs text-danger mt-1">{error}</span>}
            </div>
            <div className="col-span-2 min-w-0 flex flex-col gap-1">
                {slot === 'attach' && draft.attachTo !== null && (
                    <ChipRow prefix={t`Attach to`}>
                        {/* The Attach hint can't be cleared: the server refuses to categorize
                            the row (ADR-0041). Find another entry replaces it instead. */}
                        <ChosenChip
                            title={draft.attachTo.description ?? undefined}
                            onClear={
                                isHint
                                    ? undefined
                                    : () => {
                                          patchRow({ attachTo: null, manual: false });
                                      }
                            }
                            clearLabel={t`Clear`}
                            isDisabled={saving || willDismiss}
                        >
                            <Icon name="link" size={11} strokeWidth={2} className="shrink-0" />
                            <AttachMatchLabel match={draft.attachTo} />
                        </ChosenChip>
                    </ChipRow>
                )}
                {slot === 'matches' && (
                    <ChipRow prefix={t`Attach to`}>
                        <AttachMatchChips
                            matches={bankTransaction.attachMatches}
                            disabled={saving || willDismiss}
                            onPick={match => {
                                patchRow({ attachTo: match, manual: false });
                            }}
                            onCreateNew={() => {
                                patchRow({ attachTo: null, manual: true });
                            }}
                        />
                    </ChipRow>
                )}
                {slot === 'deferred' && (
                    <ChipRow prefix={t`Attach to`}>
                        <ChosenChip>
                            <Icon name="link" size={11} strokeWidth={2} className="shrink-0" />
                            <span className="truncate">
                                <Trans>The entry the other leg creates</Trans>
                            </span>
                        </ChosenChip>
                    </ChipRow>
                )}
                {slot === 'loan' && bankTransaction.loanPaymentHint && (
                    <ChipRow prefix={t`Loan payment`}>
                        <div className="flex flex-wrap items-center gap-1">
                            <ChoiceChipLink
                                href={{
                                    to: '/bank-transactions/$id/categorize',
                                    params: { id: bankTransaction.id },
                                    search: { loan: bankTransaction.loanPaymentHint.loanId },
                                }}
                            >
                                <Icon
                                    name="landmark"
                                    size={11}
                                    strokeWidth={2}
                                    className="shrink-0"
                                />
                                <span className="truncate">{loanName}</span>
                            </ChoiceChipLink>
                            <ChoiceChip
                                variant="ghost"
                                onPress={() => {
                                    patchRow({ manual: true });
                                }}
                                isDisabled={saving || willDismiss}
                            >
                                <Trans>Categorize normally</Trans>
                            </ChoiceChip>
                        </div>
                    </ChipRow>
                )}
                {slot === 'candidates' && suggestion !== null && (
                    <ChipRow prefix={suggestionPrefix(suggestion)}>
                        <SuggestedAccountChips
                            accountIds={suggestion.accounts.map(c => c.accountId)}
                            disabled={saving || willDismiss}
                            onPick={accountId => {
                                patchRow(suggestedAccountPatch(draft, suggestion, accountId));
                            }}
                            onOther={() => {
                                patchRow({ manual: true });
                            }}
                        />
                    </ChipRow>
                )}
                {slot === 'categorize' && (
                    <div className="grid grid-cols-2 gap-3">
                        <CounterpartyPicker
                            draft={draft}
                            selfTransfer={
                                draft.accountId !== null && ownAccountIds.has(draft.accountId)
                            }
                            onPatch={patchRow}
                            disabled={saving || willDismiss}
                        />
                        <AccountPicker
                            draft={draft}
                            currencyCode={bankTransaction.money.currencyCode}
                            excludeAccountId={bankAccount?.accountId ?? null}
                            onPatch={patchRow}
                            disabled={saving || willDismiss}
                        />
                    </div>
                )}
            </div>
            <div className="pt-2">
                <AmountCell bankTransaction={bankTransaction} catalog={catalog} />
            </div>
            <InboxRowActions
                bankTransaction={bankTransaction}
                pristine={pristine}
                disabled={saving}
                onFindEntry={() => {
                    setPickerOpen(true);
                }}
                onReset={() => {
                    onReset(bankTransaction.id);
                }}
                onDismiss={() => {
                    onDismiss([bankTransaction.id]);
                }}
            />
            {pickerOpen && (
                <AttachEntryPickerModal
                    bankTransactionId={bankTransaction.id}
                    currencyCode={bankTransaction.money.currencyCode}
                    catalog={catalog}
                    onClose={() => {
                        setPickerOpen(false);
                    }}
                    onPick={entry => {
                        setPickerOpen(false);
                        patchRow({ attachTo: toAttachMatch(entry), manual: false });
                    }}
                />
            )}
        </GridListItem>
    );
});

function toAttachMatch(entry: AttachMatch): AttachMatch {
    return {
        id: entry.id,
        date: entry.date,
        description: entry.description,
        otherAccountId: entry.otherAccountId,
        otherAccountName: entry.otherAccountName,
    };
}

/** The slot's chip row (ADR-0044): a fixed-width prefix naming what the chips are for, so the
 *  chips line up from row to row, then the chips. */
function ChipRow({ prefix, children }: { prefix: string | null; children: ReactNode }) {
    return (
        // pt-1.5 centers a single line of chips on the pickers' h-9; the prefix takes the chips'
        // own box (padding and a transparent border) so it lines up with the first line.
        <div className="min-h-9 flex items-start gap-2 min-w-0 pt-1.5">
            <span
                className="shrink-0 w-28 truncate py-0.5 border border-transparent text-xs text-fg-3"
                title={prefix ?? undefined}
            >
                {prefix !== null && `${prefix} →`}
            </span>
            <div className="min-w-0 flex-1">{children}</div>
        </div>
    );
}

function useCounterpartyNames(): ReadonlyMap<string, string> {
    const { data } = useCounterparties();
    return useMemo(() => new Map((data ?? []).map(c => [c.id, c.name])), [data]);
}

function StatusIndicator({ status }: { status: RowStatus }) {
    if (status === 'ready') {
        return (
            <span className="text-xs text-success tabular-nums inline-flex items-center gap-1">
                <span aria-hidden>●</span> <Trans>ready</Trans>
            </span>
        );
    }
    if (status === 'invalid') {
        return (
            <span className="text-xs text-warning tabular-nums inline-flex items-center gap-1">
                <span aria-hidden>⚠</span> <Trans>invalid</Trans>
            </span>
        );
    }
    if (status === 'deferred') {
        return (
            <span className="text-xs text-fg-3 tabular-nums inline-flex items-center gap-1">
                <span aria-hidden>●</span> <Trans>waiting</Trans>
            </span>
        );
    }
    return (
        <span className="text-xs text-fg-3 tabular-nums inline-flex items-center gap-1">
            <span aria-hidden>—</span>
        </span>
    );
}

/** The row was filled in from a confident Suggestion (ADR-0043) and waits for
 *  Confirm suggestions. */
function SuggestedIndicator({ suggestion }: { suggestion: Suggestion }) {
    const { t } = useLingui();
    const hint = suggestion.isSelfTransfer
        ? t`Transfer between your own accounts`
        : plural(suggestion.support, {
              one: 'Based on # similar entry',
              other: 'Based on # similar entries',
          });
    return (
        <span
            className="text-xs text-brand-primary tabular-nums inline-flex items-center gap-1"
            title={hint}
        >
            <Icon name="sparkles" size={11} strokeWidth={2} /> <Trans>suggested</Trans>
        </span>
    );
}

/** The row's Attach hint arrived pre-selected (ADR-0044) and waits for Confirm. */
function MatchedIndicator() {
    const { t } = useLingui();
    return (
        <span
            className="text-xs text-brand-primary tabular-nums inline-flex items-center gap-1"
            title={t`Matches an existing journal entry`}
        >
            <Icon name="link" size={11} strokeWidth={2} /> <Trans>matched</Trans>
        </span>
    );
}

function WillDismissIndicator() {
    return (
        <span className="text-xs text-warning tabular-nums inline-flex items-center gap-1">
            <span aria-hidden>●</span> <Trans>will dismiss</Trans>
        </span>
    );
}

/** `selfTransfer`: the row's Account is one of your own, so an empty Counterparty is the
 *  self-transfer it should be (ADR-0013(e)) rather than a field left to fill in. */
function CounterpartyPicker({
    draft,
    selfTransfer,
    onPatch,
    disabled,
}: {
    draft: RowDraft;
    selfTransfer: boolean;
    onPatch: (patch: Partial<RowDraft>) => void;
    disabled: boolean;
}) {
    const { t } = useLingui();
    return (
        <CounterpartySelect
            value={draft.counterpartyMode === 'existing' ? draft.counterpartyId : null}
            pendingName={draft.counterpartyMode === 'new' ? draft.newCounterpartyName : ''}
            onChange={id => {
                onPatch({
                    counterpartyMode: 'existing',
                    counterpartyId: id,
                    newCounterpartyName: '',
                });
            }}
            onClear={() => {
                onPatch({
                    counterpartyMode: 'existing',
                    counterpartyId: null,
                    newCounterpartyName: '',
                });
            }}
            onCreate={typed => {
                onPatch({
                    counterpartyMode: 'new',
                    counterpartyId: null,
                    newCounterpartyName: typed,
                });
            }}
            noneLabel={t`── None (self-transfer)`}
            placeholder={selfTransfer ? t`None (self-transfer)` : t`Pick counterparty…`}
            isDisabled={disabled}
            aria-label={t`Counterparty`}
        />
    );
}

function AccountPicker({
    draft,
    currencyCode,
    excludeAccountId,
    onPatch,
    disabled,
}: {
    draft: RowDraft;
    currencyCode: string;
    excludeAccountId: AccountId | null;
    onPatch: (patch: Partial<RowDraft>) => void;
    disabled: boolean;
}) {
    const { t } = useLingui();
    return (
        <AccountSelect
            value={draft.accountId}
            onChange={id => {
                onPatch({ accountId: id });
            }}
            postableOnly
            currencyCode={currencyCode}
            exclude={excludeAccountId ? [excludeAccountId] : undefined}
            placeholder={t`Pick account…`}
            isDisabled={disabled}
            aria-label={t`Account`}
        />
    );
}

function InboxRowActions({
    bankTransaction,
    pristine,
    disabled,
    onFindEntry,
    onReset,
    onDismiss,
}: {
    bankTransaction: BankTransaction;
    pristine: boolean;
    disabled: boolean;
    onFindEntry: () => void;
    onReset: () => void;
    onDismiss: () => void;
}) {
    const { t } = useLingui();

    // React Aria controls, not native ones: a native button or anchor only keeps a
    // press out of the row's selection when the press lands on the element itself,
    // not on its icon.
    return (
        <div className="flex items-center justify-end gap-1 pt-1">
            <TooltipHint hint={t`Attach to an existing entry`}>
                <AriaButton
                    onPress={onFindEntry}
                    isDisabled={disabled}
                    aria-label={t`Attach to an existing entry`}
                    className={cx(
                        IN_ROW_FOCUS,
                        'inline-flex items-center justify-center p-1 rounded-lg text-fg-3 cursor-pointer hover:text-fg-1 hover:bg-surface-2 disabled:opacity-40 disabled:cursor-default',
                    )}
                >
                    <Icon name="link" size={14} strokeWidth={2} />
                </AriaButton>
            </TooltipHint>
            <TooltipHint hint={t`Edit details (splits, custom date)`}>
                <AriaLink
                    href={{
                        to: '/bank-transactions/$id/categorize',
                        params: { id: bankTransaction.id },
                    }}
                    aria-label={t`Edit details`}
                    className={cx(
                        IN_ROW_FOCUS,
                        'inline-flex items-center justify-center p-1 rounded-lg text-fg-3 cursor-pointer hover:text-fg-1 hover:bg-surface-2',
                    )}
                >
                    <Icon name="pencil" size={14} strokeWidth={2} />
                </AriaLink>
            </TooltipHint>
            <TooltipHint hint={t`Reset draft to server suggestion`}>
                <AriaButton
                    onPress={onReset}
                    isDisabled={pristine || disabled}
                    aria-label={t`Reset draft`}
                    className={cx(
                        IN_ROW_FOCUS,
                        'inline-flex items-center justify-center p-1 rounded-lg text-fg-3 cursor-pointer hover:text-fg-1 hover:bg-surface-2 disabled:opacity-40 disabled:cursor-not-allowed',
                    )}
                >
                    <Icon name="repeat" size={14} strokeWidth={2} />
                </AriaButton>
            </TooltipHint>
            <TooltipHint hint={t`Dismiss this row`}>
                <AriaButton
                    onPress={onDismiss}
                    isDisabled={disabled}
                    aria-label={t`Dismiss`}
                    className={cx(
                        IN_ROW_FOCUS,
                        'inline-flex items-center justify-center p-1 rounded-lg text-fg-3 cursor-pointer hover:text-danger hover:bg-surface-2 disabled:opacity-40 disabled:cursor-default',
                    )}
                >
                    <Icon name="x" size={14} strokeWidth={2} />
                </AriaButton>
            </TooltipHint>
        </div>
    );
}

function UndismissButton({ bankTransaction }: { bankTransaction: BankTransaction }) {
    const { t } = useLingui();
    const undismiss = useUndismissBankTransaction();
    const toast = useToast();

    async function onClick() {
        try {
            await undismiss.mutateAsync(bankTransaction.id);
            toast.success(t`Restored to inbox.`);
        } catch (err) {
            if (err instanceof Error) {
                toast.error(err.message);
            }
        }
    }

    return (
        <div className="flex items-center justify-end">
            <Button
                variant="ghost"
                onPress={() => void onClick()}
                isDisabled={undismiss.isPending}
                aria-label={t`Undismiss`}
            >
                <Icon name="inbox" size={14} strokeWidth={2} />
                <Trans>Undismiss</Trans>
            </Button>
        </div>
    );
}

function DismissDialog({
    bankTransaction,
    onClose,
}: {
    bankTransaction: BankTransaction;
    onClose: () => void;
}) {
    const { t } = useLingui();
    const dismiss = useDismissBankTransaction();
    const toast = useToast();
    const [reason, setReason] = useState('');
    const [topError, setTopError] = useState<string | null>(null);
    const [fieldErrors, setFieldErrors] = useState<Record<string, string[]> | null>(null);

    async function submit() {
        setTopError(null);
        setFieldErrors(null);
        try {
            await dismiss.mutateAsync({ id: bankTransaction.id, reason });
            toast.success(t`Dismissed.`);
            onClose();
        } catch (err) {
            handleFormError(err, { setFieldErrors, setTopError, toast: toast.error });
        }
    }

    return (
        <Modal
            open
            onClose={onClose}
            title={t`Dismiss bank transaction`}
            description={t`Mark this row as not needing a journal entry. You can undismiss later.`}
            width="sm"
        >
            <Form
                validationErrors={fieldErrors ?? undefined}
                onSubmit={e => {
                    e.preventDefault();
                    void submit();
                }}
            >
                <FormErrorBanner message={topError} />
                <TextField
                    multiline
                    rows={3}
                    name="Reason"
                    label={t`Reason`}
                    value={reason}
                    onChange={setReason}
                    isRequired
                    maxLength={500}
                    autoFocus
                    placeholder={t`e.g. settled by journal entry X`}
                />
                <ModalFooter>
                    <Button variant="ghost" onPress={onClose} isDisabled={dismiss.isPending}>
                        <Trans>Cancel</Trans>
                    </Button>
                    <Button variant="primary" type="submit" isDisabled={dismiss.isPending}>
                        {dismiss.isPending ? t`Dismissing…` : t`Dismiss`}
                    </Button>
                </ModalFooter>
            </Form>
        </Modal>
    );
}

function StageDismissDialog({
    count,
    onClose,
    onConfirm,
}: {
    count: number;
    onClose: () => void;
    onConfirm: (reason: string) => void;
}) {
    const { t } = useLingui();
    const [reason, setReason] = useState('');
    const trimmed = reason.trim();
    const canSubmit = trimmed.length > 0;

    function submit() {
        if (!canSubmit) return;
        onConfirm(trimmed);
    }

    return (
        <Modal
            open
            onClose={onClose}
            title={t`Dismiss ${plural(count, {
                one: '# bank transaction',
                other: '# bank transactions',
            })}`}
            description={t`Stage these rows for dismissal. Save-all to commit; until then you can review or reset per row.`}
            width="sm"
        >
            <Form
                onSubmit={e => {
                    e.preventDefault();
                    submit();
                }}
            >
                <TextField
                    multiline
                    rows={3}
                    label={t`Reason`}
                    value={reason}
                    onChange={setReason}
                    isRequired
                    maxLength={500}
                    autoFocus
                    placeholder={t`e.g. fee corrections, self-transfer siblings`}
                />
                <ModalFooter>
                    <Button variant="ghost" onPress={onClose}>
                        <Trans>Cancel</Trans>
                    </Button>
                    <Button variant="primary" type="submit" isDisabled={!canSubmit}>
                        <Plural value={count} one="Dismiss # row" other="Dismiss # rows" />
                    </Button>
                </ModalFooter>
            </Form>
        </Modal>
    );
}
