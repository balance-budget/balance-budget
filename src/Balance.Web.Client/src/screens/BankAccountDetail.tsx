import { useState } from 'react';
import { useLingui } from '@lingui/react/macro';
import {
    formatBankAccountLabel,
    useBankAccount,
    useDeleteBankAccount,
    type BankAccount,
} from '../api/bankAccounts';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ErrorState } from '../components/ErrorState';
import { Panel, SectionHead } from '../components/Panel';
import { usePageHeader } from '../components/PageHeader';
import { Skeleton } from '../components/Skeleton';
import { useToast } from '../components/ui/Toast';
import { BANK_ACCOUNT_TYPE_LABELS } from '../i18n/labels';
import type { BankAccountId } from '../lib/domain';
import { handleActionError } from '../lib/formErrors';
import { BankAccountFormModal } from './BankAccountForm';
import { EntityActions } from '../components/EntityActions';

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
                        <EntityActions
                            onEdit={() => {
                                setEditing(true);
                            }}
                            onDelete={() => {
                                setDeleting(true);
                            }}
                        />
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
