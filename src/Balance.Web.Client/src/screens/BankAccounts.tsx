import { useState } from 'react';
import type { ToOptions } from '@tanstack/react-router';
import { Trans, useLingui } from '@lingui/react/macro';
import { msg, t } from '@lingui/core/macro';
import type { MessageDescriptor } from '@lingui/core';
import {
    BANK_ACCOUNT_OWNER_FILTERS,
    formatBankAccountLabel,
    formatBankAccountSubline,
    useBankAccount,
    useBankAccountsPage,
    useDeleteBankAccount,
    type BankAccount,
    type BankAccountOwnerFilter,
} from '../api/bankAccounts';
import { useAccounts } from '../api/accounts';
import { useCounterparties } from '../api/counterparties';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ErrorState } from '../components/ErrorState';
import { Icon } from '../components/Icon';
import { Pagination } from '../components/Pagination';
import { Panel, SectionHead } from '../components/Panel';
import { usePageHeader } from '../components/PageHeader';
import { Skeleton } from '../components/Skeleton';
import { useToast } from '../components/ui/Toast';
import { SearchField } from '../components/ui/SearchField';
import { ToggleButton, ToggleButtonGroup } from '../components/ui/ToggleButtonGroup';
import { RowLink } from '../components/ui/RowLink';
import { Cell, Column, Row, Table, TableBody, TableHeader } from '../components/ui/Table';
import { BANK_ACCOUNT_TYPE_LABELS } from '../i18n/labels';
import type { BankAccountId } from '../lib/domain';
import { handleActionError } from '../lib/formErrors';
import { useDebouncedValue } from '../lib/useDebouncedValue';
import { BankAccountFormModal } from './BankAccountForm';
import { bankAccountTypeIcon } from '../lib/visualHints';

const PAGE_SIZE = 50;

const OWNER_FILTER_LABELS: Record<BankAccountOwnerFilter, MessageDescriptor> = {
    Mine: msg`Mine`,
    Others: msg`Others`,
};

type Props = {
    owner: BankAccountOwnerFilter;
    page: number;
    q: string;
    onOwnerChange: (owner: BankAccountOwnerFilter) => void;
    hrefForPage: (page: number) => ToOptions;
    onSearchChange: (q: string) => void;
};

export function BankAccounts({
    owner,
    page,
    q,
    onOwnerChange,
    hrefForPage,
    onSearchChange,
}: Props) {
    const { t } = useLingui();
    const [creating, setCreating] = useState(false);

    return (
        <>
            <Panel>
                <SectionHead
                    subtitle={t`The real-world bank accounts behind your ledger accounts and counterparties.`}
                    action={
                        <button
                            type="button"
                            onClick={() => {
                                setCreating(true);
                            }}
                            className="inline-flex items-center gap-2 px-3 py-[7px] rounded-lg bg-brand-primary text-white text-sm font-medium hover:bg-brand-primary-dark"
                        >
                            <Icon name="plus" size={14} strokeWidth={2} />
                            <Trans>New bank account</Trans>
                        </button>
                    }
                />
                <OwnerFilterChips value={owner} onChange={onOwnerChange} />
                <div className="mb-4">
                    <SearchField
                        aria-label={t`Search bank accounts`}
                        value={q}
                        onChange={onSearchChange}
                        placeholder={t`Search bank accounts…`}
                    />
                </div>
                <BankAccountList owner={owner} page={page} q={q} hrefForPage={hrefForPage} />
            </Panel>

            {creating && (
                <BankAccountFormModal
                    mode="create"
                    onClose={() => {
                        setCreating(false);
                    }}
                />
            )}
        </>
    );
}

function OwnerFilterChips({
    value,
    onChange,
}: {
    value: BankAccountOwnerFilter;
    onChange: (owner: BankAccountOwnerFilter) => void;
}) {
    const { i18n, t } = useLingui();
    return (
        <ToggleButtonGroup
            aria-label={t`Owner filter`}
            className="mb-4"
            disallowEmptySelection
            selectedKeys={[value]}
            onSelectionChange={keys => {
                const next = [...keys][0];
                if (next !== undefined) onChange(next as BankAccountOwnerFilter);
            }}
        >
            {BANK_ACCOUNT_OWNER_FILTERS.map(o => (
                <ToggleButton key={o} id={o}>
                    {i18n._(OWNER_FILTER_LABELS[o])}
                </ToggleButton>
            ))}
        </ToggleButtonGroup>
    );
}

function BankAccountList({
    owner,
    page,
    q,
    hrefForPage,
}: {
    owner: BankAccountOwnerFilter;
    page: number;
    q: string;
    hrefForPage: (page: number) => ToOptions;
}) {
    const { t } = useLingui();
    const skip = (page - 1) * PAGE_SIZE;
    const debouncedQ = useDebouncedValue(q, 200);
    const query = useBankAccountsPage(skip, PAGE_SIZE, debouncedQ, owner);
    const accounts = useAccounts();
    const counterparties = useCounterparties();

    if (query.isPending) {
        return (
            <div className="flex flex-col gap-3">
                <Skeleton className="h-12 w-full" />
                <Skeleton className="h-12 w-full" />
                <Skeleton className="h-12 w-full" />
            </div>
        );
    }

    if (query.isError) {
        return (
            <ErrorState
                message={t`Couldn't load bank accounts.`}
                onRetry={() => void query.refetch()}
            />
        );
    }

    const items = query.data.items;

    if (items.length === 0 && debouncedQ !== '') {
        return (
            <div className="py-8 text-center text-sm text-fg-2">
                <Trans>No matches for “{debouncedQ}”.</Trans>
            </div>
        );
    }

    if (items.length === 0 && page === 1) {
        const title =
            owner === 'Mine'
                ? t`No bank accounts of your own yet.`
                : t`No counterparty bank accounts.`;
        const hint =
            owner === 'Mine'
                ? t`Add one to attach to a ledger account.`
                : t`Counterparty bank accounts appear as you categorize imported transactions.`;
        return (
            <div className="py-8 flex flex-col items-center gap-2 text-center">
                <span className="text-sm text-fg-2">{title}</span>
                <span className="text-xs text-fg-3">{hint}</span>
            </div>
        );
    }

    const accountsById = new Map((accounts.data ?? []).map(a => [a.id, a]));
    const counterpartiesById = new Map((counterparties.data ?? []).map(c => [c.id, c]));

    return (
        <div>
            <div className="overflow-x-auto">
                <Table aria-label={t`Bank accounts`}>
                    <TableHeader>
                        <Column isRowHeader>
                            <Trans>Bank account</Trans>
                        </Column>
                        <Column width={200}>
                            <Trans>Owner</Trans>
                        </Column>
                    </TableHeader>
                    <TableBody items={items}>
                        {ba => (
                            <BankAccountRow
                                bankAccount={ba}
                                ownerLabel={resolveOwnerLabel(ba, accountsById, counterpartiesById)}
                            />
                        )}
                    </TableBody>
                </Table>
            </div>
            <Pagination
                page={page}
                pageSize={PAGE_SIZE}
                totalCount={query.data.totalCount}
                hrefForPage={hrefForPage}
            />
        </div>
    );
}

function resolveOwnerLabel(
    ba: BankAccount,
    accountsById: Map<string, { name: string }>,
    counterpartiesById: Map<string, { name: string }>,
): string {
    if (ba.accountId) {
        return accountsById.get(ba.accountId)?.name ?? t`Unknown account`;
    }
    if (ba.counterpartyId) {
        return counterpartiesById.get(ba.counterpartyId)?.name ?? t`Unknown counterparty`;
    }
    return '—';
}

function BankAccountRow({
    bankAccount,
    ownerLabel,
}: {
    bankAccount: BankAccount;
    ownerLabel: string;
}) {
    const { t } = useLingui();
    const ownerKind = bankAccount.accountId ? t`Account` : t`Counterparty`;
    const href = {
        to: '/settings/bank-accounts/$id',
        params: { id: String(bankAccount.id) },
    } as const;

    return (
        <Row id={bankAccount.id} href={href} className="cursor-pointer">
            <Cell>
                <RowLink href={href} className="flex items-center gap-3">
                    <span className="shrink-0 inline-flex items-center justify-center w-9 h-9 rounded-xl bg-brand-primary-soft text-brand-primary">
                        <Icon
                            name={bankAccountTypeIcon(bankAccount.type)}
                            size={16}
                            strokeWidth={2}
                        />
                    </span>
                    <div className="min-w-0 flex flex-col leading-tight">
                        <span className="text-sm font-medium text-fg-1 truncate">
                            {formatBankAccountLabel(bankAccount)}
                        </span>
                        <span className="text-xs text-fg-3 tabular-nums truncate">
                            {formatBankAccountSubline(bankAccount)}
                        </span>
                    </div>
                </RowLink>
            </Cell>
            <Cell>
                <div className="flex flex-col leading-tight">
                    <span className="text-xs text-fg-3 uppercase tracking-wider">{ownerKind}</span>
                    <span className="text-xs text-fg-2 truncate max-w-[200px]">{ownerLabel}</span>
                </div>
            </Cell>
        </Row>
    );
}

export function BankAccountDetail({ id }: { id: BankAccountId }) {
    const { t } = useLingui();
    const query = useBankAccount(id);
    const [editing, setEditing] = useState(false);
    const [deleting, setDeleting] = useState(false);

    // TopBar owns the title (the bank account label) under a "Bank accounts"
    // breadcrumb; this panel keeps the actions and the detail fields.
    usePageHeader({
        title: query.data ? formatBankAccountLabel(query.data) : undefined,
        breadcrumb: [{ label: t`Bank accounts`, href: { to: '/settings/bank-accounts' } }],
    });

    if (query.isPending) {
        return (
            <Panel>
                <Skeleton className="h-6 w-1/3 mb-3" />
                <Skeleton className="h-4 w-1/2" />
            </Panel>
        );
    }

    if (query.isError) {
        return (
            <Panel>
                <ErrorState
                    message={t`Couldn't load bank account.`}
                    onRetry={() => void query.refetch()}
                />
            </Panel>
        );
    }

    const ba = query.data;

    return (
        <>
            <Panel>
                {/* Name + back navigation live in the TopBar (breadcrumb +
                 *  label); this header carries just the entity actions. */}
                <SectionHead
                    action={
                        <div className="flex items-center gap-2 shrink-0">
                            <button
                                type="button"
                                onClick={() => {
                                    setEditing(true);
                                }}
                                className="inline-flex items-center gap-2 px-3 py-[7px] rounded-lg text-sm font-medium text-fg-2 hover:text-fg-1 hover:bg-surface-2"
                            >
                                <Icon name="pencil" size={14} strokeWidth={2} />
                                <Trans>Edit</Trans>
                            </button>
                            <button
                                type="button"
                                onClick={() => {
                                    setDeleting(true);
                                }}
                                className="inline-flex items-center gap-2 px-3 py-[7px] rounded-lg text-sm font-medium text-fg-2 hover:text-danger hover:bg-surface-2"
                            >
                                <Icon name="trash" size={14} strokeWidth={2} />
                                <Trans>Delete</Trans>
                            </button>
                        </div>
                    }
                />
                <BankAccountDetails bankAccount={ba} />
            </Panel>

            {editing && (
                <BankAccountFormModal
                    mode="edit"
                    bankAccount={ba}
                    onClose={() => {
                        setEditing(false);
                    }}
                />
            )}
            {deleting && (
                <DeleteBankAccountDialog
                    bankAccount={ba}
                    onClose={() => {
                        setDeleting(false);
                    }}
                />
            )}
        </>
    );
}

function BankAccountDetails({ bankAccount }: { bankAccount: BankAccount }) {
    const { t, i18n } = useLingui();
    return (
        <dl className="grid grid-cols-1 sm:grid-cols-2 gap-x-6 gap-y-3 text-sm">
            <Field label={t`Type`} value={i18n._(BANK_ACCOUNT_TYPE_LABELS[bankAccount.type])} />
            <Field label={t`IBAN`} value={bankAccount.iban} />
            <Field label={t`Account number`} value={bankAccount.accountNumber} />
            <Field label={t`Card identifier`} value={bankAccount.cardIdentifier} />
            <Field label={t`BIC`} value={bankAccount.bic} />
            <Field label={t`Bank name`} value={bankAccount.bankName} />
            <Field label={t`Account holder`} value={bankAccount.accountHolderName} />
            <Field label={t`Currency`} value={bankAccount.currencyCode} />
            <Field label={t`Importer`} value={bankAccount.importerKey} />
        </dl>
    );
}

function Field({ label, value }: { label: string; value: string | null }) {
    return (
        <div className="flex flex-col gap-[2px]">
            <dt className="text-xs text-fg-3 uppercase tracking-wider">{label}</dt>
            <dd className="text-fg-1 tabular-nums">{value ?? '—'}</dd>
        </div>
    );
}

function DeleteBankAccountDialog({
    bankAccount,
    onClose,
}: {
    bankAccount: BankAccount;
    onClose: () => void;
}) {
    const { t } = useLingui();
    const del = useDeleteBankAccount();
    const toast = useToast();
    const [error, setError] = useState<string | null>(null);

    async function onConfirm() {
        setError(null);
        try {
            await del.mutateAsync(bankAccount.id);
            toast.success(t`Bank account deleted.`);
            onClose();
        } catch (err) {
            handleActionError(err, { setError, toast: toast.error });
        }
    }

    return (
        <ConfirmDialog
            open
            onClose={onClose}
            onConfirm={() => void onConfirm()}
            title={t`Delete this bank account?`}
            message={t`This can't be undone.`}
            confirmLabel={t`Delete`}
            variant="destructive"
            busy={del.isPending}
            error={error}
        />
    );
}
