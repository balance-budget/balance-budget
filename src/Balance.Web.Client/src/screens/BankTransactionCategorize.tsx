import { useMemo, useState } from 'react';
import { Form } from 'react-aria-components';
import { Link, useNavigate } from '@tanstack/react-router';
import { Plural, Trans, useLingui } from '@lingui/react/macro';
import { useAccounts } from '../api/accounts';
import { useBankAccounts, type BankAccount } from '../api/bankAccounts';
import {
    attachHintOf,
    useAttachBankTransaction,
    useBankTransaction,
    useCategorizeBankTransaction,
    type BankTransaction,
    type BankTransactionDetail,
} from '../api/bankTransactions';
import { useCounterparties } from '../api/counterparties';
import { useCurrencyCatalog, type CurrencyCatalog } from '../api/currencies';
import { useLoanPaymentProposal, type LoanProposal } from '../api/loans';
import { AccountSelect } from '../components/AccountSelect';
import { AttachEntryPickerModal, AttachMatchLabel } from '../components/AttachEntryPicker';
import { BankTransactionDetails } from '../components/BankTransactionDetails';
import { Checkbox } from '../components/ui/Checkbox';
import { ErrorState } from '../components/ErrorState';
import { FieldError } from '../components/FieldError';
import { FormErrorBanner } from '../components/FormErrorBanner';
import { SuggestedAccountChips } from '../components/SuggestedAccountChips';
import { Icon } from '../components/Icon';
import { usePageHeader } from '../components/PageHeader';
import { Panel, SectionHead } from '../components/Panel';
import { Skeleton } from '../components/Skeleton';
import { DatePicker } from '../components/ui/DatePicker';
import { TextField } from '../components/ui/TextField';
import { useToast } from '../components/ui/Toast';
import { todayIso } from '../lib/dates';
import {
    type AccountId,
    type BankAccountId,
    type BankTransactionId,
    type JournalEntryId,
    type LoanId,
} from '../lib/domain';
import { handleFormError } from '../lib/formErrors';
import { formatMoney, scaleOf } from '../lib/money';
import {
    buildRequest,
    computeTotals,
    emptyLine,
    formatMagnitudeFor,
    initialForm,
    linesFromLoanProposal,
    type CategorizeFormState,
    type FieldErrors,
    type LineInput,
} from './bankTransactionCategorize.state';
import { Button, ButtonLink, IconButton } from '../components/ui/Button';
import { MoneyField } from '../components/MoneyField';
import { CounterpartySelect } from '../components/CounterpartySelect';
import { EmptyState } from '../components/EmptyState';

type Props = { id: BankTransactionId; loanId: LoanId | null };

export function BankTransactionCategorize({ id, loanId }: Props) {
    const { t } = useLingui();
    usePageHeader({
        breadcrumb: [{ label: t`Bank transactions`, href: { to: '/bank-transactions' } }],
    });
    const bt = useBankTransaction(id);
    const accounts = useAccounts();
    const counterparties = useCounterparties();
    const bankAccounts = useBankAccounts();
    const catalog = useCurrencyCatalog();

    if (bt.isPending || accounts.isPending || counterparties.isPending || bankAccounts.isPending) {
        return (
            <Panel>
                <Skeleton className="h-6 w-1/3 mb-3" />
                <Skeleton className="h-4 w-1/2" />
            </Panel>
        );
    }

    if (bt.isError) {
        return (
            <Panel>
                <ErrorState
                    message={t`Couldn't load bank transaction.`}
                    onRetry={() => void bt.refetch()}
                />
            </Panel>
        );
    }

    if (accounts.isError) {
        return (
            <Panel>
                <ErrorState
                    message={t`Couldn't load accounts.`}
                    onRetry={() => void accounts.refetch()}
                />
            </Panel>
        );
    }

    if (counterparties.isError) {
        return (
            <Panel>
                <ErrorState
                    message={t`Couldn't load counterparties.`}
                    onRetry={() => void counterparties.refetch()}
                />
            </Panel>
        );
    }

    if (bankAccounts.isError) {
        return (
            <Panel>
                <ErrorState
                    message={t`Couldn't load bank accounts.`}
                    onRetry={() => void bankAccounts.refetch()}
                />
            </Panel>
        );
    }

    if (bt.data.journalEntryId !== null || bt.data.dismissedAt !== null) {
        return <NotCategorizableState bt={bt.data} />;
    }

    return (
        <CategorizeForm
            bt={bt.data}
            loanId={loanId}
            bankAccounts={bankAccounts.data}
            catalog={catalog}
        />
    );
}

function NotCategorizableState({ bt }: { bt: BankTransaction }) {
    const { t } = useLingui();
    const reason = bt.journalEntryId
        ? t`This row already has a journal entry.`
        : t`This row is dismissed. Undismiss it first to categorize.`;
    return (
        <Panel>
            <EmptyState title={reason} />
        </Panel>
    );
}

function CategorizeForm({
    bt,
    loanId,
    bankAccounts,
    catalog,
}: {
    bt: BankTransactionDetail;
    loanId: LoanId | null;
    bankAccounts: BankAccount[];
    catalog: CurrencyCatalog;
}) {
    const { t } = useLingui();
    const categorize = useCategorizeBankTransaction();
    const toast = useToast();
    const navigate = useNavigate();

    const scale = scaleOf(bt.money.currencyCode, catalog);

    const formatMagnitude = formatMagnitudeFor(scale);

    const [form, setForm] = useState<CategorizeFormState>(() =>
        initialForm({
            today: todayIso(),
            bookingDate: bt.bookingDate,
            description: bt.description,
            suggestion: loanId === null ? bt.suggestion : null,
            btAmountMinor: bt.money.amount,
            formatMagnitude,
        }),
    );
    const [topError, setTopError] = useState<string | null>(null);
    const [fieldErrors, setFieldErrors] = useState<FieldErrors | null>(null);

    // Loan mode (ADR-0025): pre-fill the engine's per-part interest/principal
    // proposal for the BT's month. The user confirms rather than calculates;
    // every amount stays editable because the bank's actual charge wins.
    const proposal = useLoanPaymentProposal(loanId, bt.bookingDate);
    const [includedParts, setIncludedParts] = useState<ReadonlySet<string> | null>(null);

    // Whether the user has edited the lines, so the loan-mode pre-fill doesn't
    // clobber their edits when the proposal lands.
    const [pristine, setPristine] = useState(true);

    // Loan-mode pre-fill: (re-)apply whenever the proposal lands or the part
    // subset changes; manual edits stop the re-fill until the subset changes
    // again (changing the subset is an explicit "start over from the engine").
    const [appliedLoanKey, setAppliedLoanKey] = useState<string | null>(null);
    const loanProposal = proposal.data;
    const loanKey =
        loanProposal === undefined
            ? null
            : `${loanProposal.loanId}|${includedParts === null ? '*' : [...includedParts].sort().join(',')}`;
    if (loanProposal && loanKey !== appliedLoanKey && (appliedLoanKey !== null || pristine)) {
        setAppliedLoanKey(loanKey);
        setPristine(true);
        setForm(prev => ({
            ...prev,
            lines: linesFromLoanProposal(loanProposal, includedParts, formatMagnitude),
        }));
    }

    function setLines(updater: (lines: LineInput[]) => LineInput[]) {
        setPristine(false);
        setForm(prev => ({ ...prev, lines: updater(prev.lines) }));
    }

    function updateLine(index: number, patch: Partial<LineInput>) {
        setLines(prev => prev.map((line, i) => (i === index ? { ...line, ...patch } : line)));
    }

    function addLine() {
        setLines(prev => [...prev, emptyLine()]);
    }

    function removeLine(index: number) {
        setLines(prev => {
            const next = prev.filter((_, i) => i !== index);
            return next.length === 0 ? [emptyLine()] : next;
        });
    }

    // The row's proposed exit, as on the Inbox row (ADR-0044). A row with an Attach hint can't
    // be categorized (ADR-0041); one with several matches only after the user opts out.
    const [createNew, setCreateNew] = useState(false);
    const hint = attachHintOf(bt);
    const attachFirst =
        loanId === null && (hint !== null || (bt.attachMatches.length > 0 && !createNew));

    const totals = computeTotals(form.lines, bt.money.amount, scale);
    const candidates =
        loanId === null && form.lines.length === 1 && form.lines[0]?.accountId === null
            ? (bt.suggestion?.accounts.map(a => a.accountId) ?? [])
            : [];

    async function submit() {
        setTopError(null);
        setFieldErrors(null);
        const result = buildRequest(form, bt.money.amount, scale);
        if (!result.ok) {
            setFieldErrors(result.fieldErrors);
            if (result.topError) setTopError(result.topError);
            return;
        }
        try {
            const journalEntryId = await categorize.mutateAsync({
                id: bt.id,
                request: result.request,
            });
            toast.success(t`Categorized.`);
            await navigate({ to: '/journal/$id', params: { id: journalEntryId } });
        } catch (err) {
            handleFormError(err, { setFieldErrors, setTopError, toast: toast.error });
        }
    }

    return (
        <Form
            validationErrors={fieldErrors ?? undefined}
            onSubmit={e => {
                e.preventDefault();
                void submit();
            }}
        >
            <Panel>
                <SectionHead subtitle={t`Turn this bank row into a journal entry.`} />
                <div className="mb-4">
                    <BankTransactionDetails bt={bt} catalog={catalog} />
                </div>
                {loanId !== null ? (
                    <LoanModePanel
                        bt={bt}
                        proposal={proposal.data ?? null}
                        includedParts={includedParts}
                        onToggle={partId => {
                            setIncludedParts(prev => {
                                const all = new Set(
                                    (proposal.data?.lines ?? []).map(l => l.loanPartId as string),
                                );
                                const next = new Set(prev ?? all);
                                if (next.has(partId)) next.delete(partId);
                                else next.add(partId);
                                return next;
                            });
                        }}
                    />
                ) : (
                    <AttachOptionsPanel
                        bt={bt}
                        catalog={catalog}
                        attachFirst={attachFirst}
                        onCreateNew={
                            hint === null
                                ? () => {
                                      setCreateNew(true);
                                  }
                                : null
                        }
                        onShowMatches={
                            createNew
                                ? () => {
                                      setCreateNew(false);
                                  }
                                : null
                        }
                    />
                )}
                {attachFirst ? null : (
                    <>
                        <FormErrorBanner message={topError} />
                        <HeaderInputs
                            form={form}
                            onPatch={patch => {
                                setForm(prev => ({ ...prev, ...patch }));
                            }}
                        />
                    </>
                )}
            </Panel>

            {!attachFirst && (
                <Panel>
                    {candidates.length > 0 && (
                        <div className="flex flex-wrap items-center gap-2 mb-3">
                            <span className="text-xs text-fg-3">
                                <Trans>Suggested</Trans>
                            </span>
                            <SuggestedAccountChips
                                accountIds={candidates}
                                onPick={accountId => {
                                    updateLine(0, { accountId });
                                }}
                            />
                        </div>
                    )}
                    <Lines
                        lines={form.lines}
                        bankAccounts={bankAccounts}
                        bankTransactionBankAccountId={bt.bankAccountId}
                        currencyCode={bt.money.currencyCode}
                        fieldErrors={fieldErrors}
                        onUpdate={updateLine}
                        onAdd={addLine}
                        onRemove={removeLine}
                    />
                    <UnallocatedFooter
                        totals={totals}
                        currencyCode={bt.money.currencyCode}
                        catalog={catalog}
                    />
                    <div className="flex items-center justify-end gap-2 mt-4 pt-3 border-t border-border-soft">
                        <ButtonLink variant="ghost" href={{ to: '/bank-transactions' }}>
                            <Trans>Cancel</Trans>
                        </ButtonLink>
                        <Button variant="primary" type="submit" isDisabled={categorize.isPending}>
                            {categorize.isPending ? t`Categorizing…` : t`Categorize`}
                        </Button>
                    </div>
                </Panel>
            )}
        </Form>
    );
}

function HeaderInputs({
    form,
    onPatch,
}: {
    form: CategorizeFormState;
    onPatch: (patch: Partial<CategorizeFormState>) => void;
}) {
    const { t } = useLingui();
    return (
        <div className="grid grid-cols-1 lg:grid-cols-[140px_1fr_minmax(220px,300px)] gap-3">
            <DatePicker
                label={t`Date`}
                name="Date"
                value={form.date}
                onChange={date => {
                    onPatch({ date });
                }}
                isRequired
            />
            <TextField
                label={t`Description`}
                name="Description"
                value={form.description}
                onChange={description => {
                    onPatch({ description });
                }}
                maxLength={500}
                placeholder={t`Optional`}
            />
            <CounterpartyInput form={form} onPatch={onPatch} />
        </div>
    );
}

function CounterpartyInput({
    form,
    onPatch,
}: {
    form: CategorizeFormState;
    onPatch: (patch: Partial<CategorizeFormState>) => void;
}) {
    const { t } = useLingui();
    return (
        <CounterpartySelect
            label={t`Counterparty`}
            name={form.counterpartyMode === 'existing' ? 'CounterpartyId' : 'NewCounterparty.Name'}
            value={form.counterpartyMode === 'existing' ? form.counterpartyId : null}
            pendingName={form.counterpartyMode === 'new' ? form.newCounterpartyName : ''}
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
            placeholder={t`Pick counterparty…`}
        />
    );
}

function Lines({
    lines,
    bankAccounts,
    bankTransactionBankAccountId,
    currencyCode,
    fieldErrors,
    onUpdate,
    onAdd,
    onRemove,
}: {
    lines: LineInput[];
    bankAccounts: BankAccount[];
    bankTransactionBankAccountId: BankAccountId;
    currencyCode: string;
    fieldErrors: FieldErrors | null;
    onUpdate: (index: number, patch: Partial<LineInput>) => void;
    onAdd: () => void;
    onRemove: (index: number) => void;
}) {
    // Only exclude the BT's own bank-side account (otherwise the JE would
    // credit and debit the same account, since the server adds that line).
    // Other user-owned accounts must remain pickable so self-transfers
    // (Current → Savings, Current → Credit Card) work — see ADR 0013(e).
    const ownBankSideAccountId = useMemo(() => {
        const ba = bankAccounts.find(b => b.id === bankTransactionBankAccountId);
        return ba?.accountId ?? null;
    }, [bankAccounts, bankTransactionBankAccountId]);

    return (
        <div className="flex flex-col">
            <div className="hidden lg:grid grid-cols-[1fr_140px_minmax(140px,1fr)_32px] gap-3 px-2 pb-2 text-xs text-fg-3 uppercase tracking-wider border-b border-border-soft">
                <span>
                    <Trans>Account</Trans>
                </span>
                <span className="text-right">
                    <Trans>Amount</Trans>
                </span>
                <span>
                    <Trans>Description</Trans>
                </span>
                <span />
            </div>
            {lines.map((line, i) => (
                <LineRow
                    key={line.id}
                    line={line}
                    index={i}
                    canRemove={lines.length > 1}
                    currencyCode={currencyCode}
                    excludeAccountId={ownBankSideAccountId}
                    onUpdate={onUpdate}
                    onRemove={onRemove}
                />
            ))}
            <FieldError name="Lines" errors={fieldErrors} />
            <div className="mt-2">
                <Button variant="ghost" onPress={onAdd}>
                    <Icon name="plus" size={12} strokeWidth={2} />
                    <Trans>Add line</Trans>
                </Button>
            </div>
        </div>
    );
}

function LineRow({
    line,
    index,
    canRemove,
    currencyCode,
    excludeAccountId,
    onUpdate,
    onRemove,
}: {
    line: LineInput;
    index: number;
    canRemove: boolean;
    currencyCode: string;
    excludeAccountId: AccountId | null;
    onUpdate: (index: number, patch: Partial<LineInput>) => void;
    onRemove: (index: number) => void;
}) {
    const { t } = useLingui();
    return (
        <div className="grid grid-cols-1 lg:grid-cols-[1fr_140px_minmax(140px,1fr)_32px] gap-3 items-start px-2 py-2 border-b border-border-soft last:border-b-0">
            <AccountSelect
                name={`lines[${index.toString()}].accountId`}
                value={line.accountId}
                onChange={accountId => {
                    onUpdate(index, { accountId });
                }}
                postableOnly
                currencyCode={currencyCode}
                exclude={excludeAccountId ? [excludeAccountId] : undefined}
                placeholder={t`Pick account…`}
                aria-label={t`Account`}
            />
            <MoneyField
                aria-label={t`Amount`}
                name={`lines[${index.toString()}].amount`}
                value={line.amount}
                onChange={amount => {
                    onUpdate(index, { amount });
                }}
                currencyCode={currencyCode}
            />
            <TextField
                aria-label={t`Line description`}
                value={line.description}
                onChange={description => {
                    onUpdate(index, { description });
                }}
                maxLength={500}
                placeholder={t`Optional`}
                inputClassName="text-sm"
            />
            <IconButton
                onPress={() => {
                    onRemove(index);
                }}
                isDisabled={!canRemove}
                aria-label={t`Remove this line`}
                className="self-end lg:self-start mt-[6px] hover:text-danger hover:bg-transparent"
            >
                <Icon name="trash" size={14} strokeWidth={2} />
            </IconButton>
        </div>
    );
}

function UnallocatedFooter({
    totals,
    currencyCode,
    catalog,
}: {
    totals: ReturnType<typeof computeTotals>;
    currencyCode: string;
    catalog: CurrencyCatalog;
}) {
    const targetStr = formatMoney(totals.targetMinor, currencyCode, catalog);
    const allocatedStr = formatMoney(totals.allocatedMinor, currencyCode, catalog);
    const unallocatedAbs = Math.abs(totals.unallocatedMinor);
    const unallocatedStr = formatMoney(unallocatedAbs, currencyCode, catalog);
    return (
        <div className="flex items-center justify-end gap-4 mt-3 text-xs tabular-nums">
            <span className="text-fg-3">
                <Trans>Target</Trans> <span className="font-mono text-fg-1">{targetStr}</span>
            </span>
            <span className="text-fg-3">
                <Trans>Allocated</Trans> <span className="font-mono text-fg-1">{allocatedStr}</span>
            </span>
            {totals.balanced ? (
                <span className="inline-flex items-center gap-1 text-success">
                    <Icon name="check-circle" size={12} strokeWidth={2} /> <Trans>Balanced</Trans>
                </span>
            ) : (
                <span className="inline-flex items-center gap-1 text-danger">
                    <Icon name="alert-circle" size={12} strokeWidth={2} />
                    {totals.unallocatedMinor > 0 ? (
                        <Trans>Unallocated</Trans>
                    ) : (
                        <Trans>Over by</Trans>
                    )}{' '}
                    {unallocatedStr}
                </span>
            )}
        </div>
    );
}

/**
 * Loan-aware mode header (ADR-0025): names the loan, lets the user scope the
 * payment to a subset of parts (banks that debit parts separately), and offers
 * the way back to plain categorization. The engine's proposal is applied to
 * the editable lines below.
 */
function LoanModePanel({
    bt,
    proposal,
    includedParts,
    onToggle,
}: {
    bt: BankTransactionDetail;
    proposal: LoanProposal | null;
    includedParts: ReadonlySet<string> | null;
    onToggle: (partId: string) => void;
}) {
    return (
        <div className="mb-4 px-3 py-2 rounded-lg bg-surface-2 border border-border-soft text-xs">
            <div className="flex flex-wrap items-center gap-2">
                <span className="inline-flex items-center gap-1 text-brand-primary font-medium">
                    <Icon name="landmark" size={13} strokeWidth={2} />
                    <Trans>Loan payment</Trans>
                </span>
                {proposal === null ? (
                    <span className="text-fg-3">
                        <Trans>Computing the proposal…</Trans>
                    </span>
                ) : (
                    <span className="text-fg-3">
                        <Trans>
                            Pre-filled from the schedule for {proposal.month.slice(0, 7)}. Adjust
                            the amounts to match the bank&apos;s charge.
                        </Trans>
                    </span>
                )}
                <Link
                    to="/bank-transactions/$id/categorize"
                    params={{ id: bt.id }}
                    search={{}}
                    className="ml-auto text-fg-3 hover:text-fg-1"
                >
                    <Trans>Categorize normally</Trans>
                </Link>
            </div>
            {proposal !== null && proposal.lines.length > 1 && (
                <div className="flex flex-wrap items-center gap-3 mt-2 pt-2 border-t border-border-soft">
                    <span className="text-fg-3">
                        <Trans>Parts in this payment:</Trans>
                    </span>
                    {proposal.lines.map(line => {
                        const included =
                            includedParts === null || includedParts.has(line.loanPartId);
                        return (
                            <Checkbox
                                key={line.loanPartId}
                                isSelected={included}
                                onChange={() => {
                                    onToggle(line.loanPartId);
                                }}
                            >
                                {line.label}
                            </Checkbox>
                        );
                    })}
                </div>
            )}
        </div>
    );
}

/**
 * The row's Attach options (ADR-0044). With Attach matches they lead the page and hide the
 * categorize form: the sole match (the Attach hint) or a choice among several, with an opt-out
 * to a new entry when there is no hint. Every row can still reach the wide JE-picker.
 */
function AttachOptionsPanel({
    bt,
    catalog,
    attachFirst,
    onCreateNew,
    onShowMatches,
}: {
    bt: BankTransactionDetail;
    catalog: CurrencyCatalog;
    attachFirst: boolean;
    onCreateNew: (() => void) | null;
    onShowMatches: (() => void) | null;
}) {
    const { t } = useLingui();
    const [pickerOpen, setPickerOpen] = useState(false);
    const attach = useAttachBankTransaction();
    const toast = useToast();
    const navigate = useNavigate();
    const matches = bt.attachMatches;

    async function attachTo(journalEntryId: JournalEntryId) {
        try {
            await attach.mutateAsync({ id: bt.id, journalEntryId });
            toast.success(t`Attached.`);
            await navigate({ to: '/journal/$id', params: { id: journalEntryId } });
        } catch (err) {
            if (err instanceof Error) {
                toast.error(err.message);
            }
        }
    }

    const findAnother = (
        <Button
            variant="ghost"
            onPress={() => {
                setPickerOpen(true);
            }}
            isDisabled={attach.isPending}
        >
            <Icon name="search" size={13} strokeWidth={2} />
            <Trans>Find another entry…</Trans>
        </Button>
    );

    return (
        <>
            {attachFirst ? (
                <div className="flex flex-col gap-2">
                    <span className="text-xs text-fg-3">
                        <Plural
                            value={matches.length}
                            one="This row matches an existing journal entry."
                            other="This row matches # existing journal entries. Pick the one it belongs to."
                        />
                    </span>
                    <ul className="flex flex-col gap-1">
                        {matches.map(match => (
                            <li
                                key={match.id}
                                className="px-3 py-2 rounded-lg border border-border-soft flex items-center justify-between gap-3"
                            >
                                <span className="flex flex-col leading-tight min-w-0">
                                    <span className="text-sm text-fg-1 truncate">
                                        {match.description ?? t`(no description)`}
                                    </span>
                                    <span className="text-xs text-fg-3 min-w-0">
                                        <AttachMatchLabel match={match} />
                                    </span>
                                </span>
                                <Button
                                    variant={matches.length === 1 ? 'primary' : 'secondary'}
                                    onPress={() => void attachTo(match.id)}
                                    isDisabled={attach.isPending}
                                >
                                    <Icon name="link" size={13} strokeWidth={2} />
                                    <Trans>Attach</Trans>
                                </Button>
                            </li>
                        ))}
                    </ul>
                    <div className="flex flex-wrap items-center gap-2">
                        {findAnother}
                        {onCreateNew && (
                            <Button
                                variant="ghost"
                                onPress={onCreateNew}
                                isDisabled={attach.isPending}
                            >
                                <Icon name="plus" size={13} strokeWidth={2} />
                                <Trans>Create new entry instead</Trans>
                            </Button>
                        )}
                    </div>
                </div>
            ) : (
                <div className="mb-4 flex flex-wrap items-center gap-2 text-xs">
                    {bt.loanPaymentHint && (
                        <ButtonLink
                            variant="secondary"
                            href={{
                                to: '/bank-transactions/$id/categorize',
                                params: { id: bt.id },
                                search: { loan: bt.loanPaymentHint.loanId },
                            }}
                        >
                            <Icon name="landmark" size={13} strokeWidth={2} />
                            <Trans>
                                Categorize as loan payment · {bt.loanPaymentHint.loanName}
                            </Trans>
                        </ButtonLink>
                    )}
                    {onShowMatches && (
                        <Button variant="ghost" onPress={onShowMatches}>
                            <Icon name="link" size={13} strokeWidth={2} />
                            <Plural
                                value={matches.length}
                                one="Show the matching entry"
                                other="Show the # matching entries"
                            />
                        </Button>
                    )}
                    {findAnother}
                </div>
            )}

            {pickerOpen && (
                <AttachEntryPickerModal
                    bankTransactionId={bt.id}
                    currencyCode={bt.money.currencyCode}
                    catalog={catalog}
                    onClose={() => {
                        setPickerOpen(false);
                    }}
                    onPick={entry => {
                        setPickerOpen(false);
                        void attachTo(entry.id);
                    }}
                />
            )}
        </>
    );
}
