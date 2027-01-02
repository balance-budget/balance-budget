import { useState } from 'react';
import { Trans, useLingui } from '@lingui/react/macro';
import {
    BANK_ACCOUNT_OWNER_FILTERS,
    formatBankAccountLabel,
    formatBankAccountSubline,
    useBankAccountsPage,
    type BankAccount,
    type BankAccountOwnerFilter,
} from '../api/bankAccounts';
import { useCounterparties } from '../api/counterparties';
import { ErrorState } from '../components/ErrorState';
import { Icon } from '../components/Icon';
import { Pagination } from '../components/Pagination';
import { Panel, SectionHead } from '../components/Panel';
import { Skeleton } from '../components/Skeleton';
import { SearchField } from '../components/ui/SearchField';
import { ToggleButton, ToggleButtonGroup } from '../components/ui/ToggleButtonGroup';
import { RowLink } from '../components/ui/RowLink';
import { Cell, Column, Row, Table, TableBody, TableHeader } from '../components/ui/Table';
import { BANK_ACCOUNT_OWNER_FILTER_LABELS } from '../i18n/labels';
import { useDebouncedValue } from '../lib/useDebouncedValue';
import { BankAccountFormModal } from './BankAccountForm';
import { bankAccountTypeIcon } from '../lib/visualHints';
import { Button } from '../components/ui/Button';
import { EmptyState } from '../components/EmptyState';
import { AccountLabel } from '../components/AccountLabel';

const PAGE_SIZE = 50;

type Props = {
    owner: BankAccountOwnerFilter;
    page: number;
    q: string;
    onOwnerChange: (owner: BankAccountOwnerFilter) => void;
    onSearchChange: (q: string) => void;
};

export function BankAccounts({ owner, page, q, onOwnerChange, onSearchChange }: Props) {
    const { t } = useLingui();
    const [creating, setCreating] = useState(false);

    return (
        <>
            <Panel>
                <SectionHead
                    subtitle={t`The real-world bank accounts behind your ledger accounts and counterparties.`}
                    action={
                        <Button
                            variant="primary"
                            onPress={() => {
                                setCreating(true);
                            }}
                        >
                            <Icon name="plus" size={14} strokeWidth={2} />
                            <Trans>New bank account</Trans>
                        </Button>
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
                <BankAccountList owner={owner} page={page} q={q} />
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
                    {i18n._(BANK_ACCOUNT_OWNER_FILTER_LABELS[o])}
                </ToggleButton>
            ))}
        </ToggleButtonGroup>
    );
}

function BankAccountList({
    owner,
    page,
    q,
}: {
    owner: BankAccountOwnerFilter;
    page: number;
    q: string;
}) {
    const { t } = useLingui();
    const skip = (page - 1) * PAGE_SIZE;
    const debouncedQ = useDebouncedValue(q, 200);
    const query = useBankAccountsPage(skip, PAGE_SIZE, debouncedQ, owner);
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
        return <EmptyState title={<Trans>No matches for “{debouncedQ}”.</Trans>} />;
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
        return <EmptyState title={title} hint={hint} />;
    }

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
                                counterpartyName={
                                    ba.counterpartyId === null
                                        ? null
                                        : (counterpartiesById.get(ba.counterpartyId)?.name ?? null)
                                }
                            />
                        )}
                    </TableBody>
                </Table>
            </div>
            <Pagination page={page} pageSize={PAGE_SIZE} totalCount={query.data.totalCount} />
        </div>
    );
}

function BankAccountRow({
    bankAccount,
    counterpartyName,
}: {
    bankAccount: BankAccount;
    counterpartyName: string | null;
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
                    <span className="text-xs text-fg-2 max-w-[200px]">
                        {bankAccount.accountId !== null ? (
                            <AccountLabel accountId={bankAccount.accountId} glyph="dot" />
                        ) : bankAccount.counterpartyId !== null ? (
                            <span className="block truncate">
                                {counterpartyName ?? t`Unknown counterparty`}
                            </span>
                        ) : (
                            '—'
                        )}
                    </span>
                </div>
            </Cell>
        </Row>
    );
}
