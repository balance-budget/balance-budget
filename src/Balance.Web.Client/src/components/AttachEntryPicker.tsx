import { useMemo, useState } from 'react';
import { ListBox, ListBoxItem } from 'react-aria-components';
import { Trans, useLingui } from '@lingui/react/macro';
import { useAccountIndex } from '../api/accounts';
import {
    useAttachCandidates,
    type AttachCandidate,
    type AttachMatch,
} from '../api/bankTransactions';
import type { CurrencyCatalog } from '../api/currencies';
import { accountPathText } from '../lib/accountTree';
import { formatTableDate } from '../lib/dates';
import type { BankTransactionId } from '../lib/domain';
import { formatMoney } from '../lib/money';
import { AccountLabel } from './AccountLabel';
import { ChoiceChip } from './ChoiceChip';
import { Icon } from './Icon';
import { ErrorState } from './ErrorState';
import { Skeleton } from './Skeleton';
import { Button } from './ui/Button';
import { Modal, ModalFooter } from './ui/Modal';
import { NumberField } from './ui/NumberField';
import { SearchField } from './ui/SearchField';

/** One line naming an entry a row can attach to: its date and the Account on its other side. */
export function AttachMatchLabel({ match }: { match: AttachMatch }) {
    return (
        <span className="inline-flex items-center gap-1 min-w-0">
            <span className="shrink-0 tabular-nums">{formatTableDate(match.date)} ·</span>
            <AccountLabel
                accountId={match.otherAccountId}
                fallbackName={match.otherAccountName}
                glyph="none"
            />
        </span>
    );
}

/** A row's Attach matches as one-click picks (ADR-0044), styled like a Suggestion's candidate
 *  Accounts. `onCreateNew` adds the way out to a new entry. */
export function AttachMatchChips({
    matches,
    disabled = false,
    onPick,
    onCreateNew,
}: {
    matches: readonly AttachMatch[];
    disabled?: boolean;
    onPick: (match: AttachMatch) => void;
    onCreateNew?: () => void;
}) {
    const { t } = useLingui();
    return (
        <div className="flex flex-wrap items-center gap-1" aria-label={t`Matching journal entries`}>
            {matches.map(match => (
                <ChoiceChip
                    key={match.id}
                    onPress={() => {
                        onPick(match);
                    }}
                    isDisabled={disabled}
                    title={match.description ?? undefined}
                >
                    <Icon name="link" size={11} strokeWidth={2} className="shrink-0" />
                    <AttachMatchLabel match={match} />
                </ChoiceChip>
            ))}
            {onCreateNew && (
                <ChoiceChip variant="ghost" onPress={onCreateNew} isDisabled={disabled}>
                    <Icon name="plus" size={11} strokeWidth={2} className="shrink-0" />
                    <Trans>Create new entry instead</Trans>
                </ChoiceChip>
            )}
        </div>
    );
}

/**
 * The wide JE-picker (ADR-0013): every entry that fits the Attach predicate's structure, with
 * a date window the user widens to reach near-misses the strict Attach matches leave out.
 */
export function AttachEntryPickerModal({
    bankTransactionId,
    currencyCode,
    catalog,
    onClose,
    onPick,
}: {
    bankTransactionId: BankTransactionId;
    currencyCode: string;
    catalog: CurrencyCatalog;
    onClose: () => void;
    onPick: (entry: AttachCandidate) => void;
}) {
    const { t } = useLingui();
    const [days, setDays] = useState(14);
    const candidates = useAttachCandidates(bankTransactionId, days);
    const [query, setQuery] = useState('');

    const byId = useAccountIndex();
    const filtered = useMemo(() => {
        const data = candidates.data ?? [];
        const q = query.trim().toLowerCase();
        if (q.length === 0) return data;
        return data.filter(
            c =>
                (c.description ?? '').toLowerCase().includes(q) ||
                accountPathText(byId, c.otherAccountId, c.otherAccountName)
                    .toLowerCase()
                    .includes(q) ||
                c.date.includes(q),
        );
    }, [byId, candidates.data, query]);

    return (
        <Modal
            open
            onClose={onClose}
            title={t`Find an entry to attach to`}
            description={t`Entries with an open slot for this row. Widen the date window to find near-misses.`}
            width="md"
        >
            <div className="flex flex-wrap items-center gap-3 mb-3">
                <NumberField
                    label={t`Date window (±days)`}
                    minValue={0}
                    maxValue={365}
                    value={days}
                    onChange={value => {
                        setDays(Number.isNaN(value) ? 0 : Math.max(0, Math.min(365, value)));
                    }}
                    className="flex-row items-center gap-2"
                    inputClassName="w-20"
                />
                <SearchField
                    aria-label={t`Filter candidates`}
                    value={query}
                    onChange={setQuery}
                    placeholder={t`Filter…`}
                    className="flex-1 min-w-[160px]"
                />
            </div>

            {candidates.isPending && <Skeleton className="h-6 w-full mb-2" />}
            {candidates.isError && (
                <ErrorState
                    message={t`Couldn't load candidates.`}
                    onRetry={() => void candidates.refetch()}
                />
            )}
            {candidates.data && filtered.length === 0 && (
                <p className="text-xs text-fg-3">
                    <Trans>No entries in this window. Try a wider date range.</Trans>
                </p>
            )}

            {filtered.length > 0 && (
                <ListBox
                    aria-label={t`Matching journal entries`}
                    items={filtered}
                    onAction={key => {
                        const picked = filtered.find(c => c.id === key);
                        if (picked) onPick(picked);
                    }}
                    className="flex flex-col gap-1 max-h-80 overflow-auto outline-none"
                >
                    {candidate => (
                        <ListBoxItem
                            textValue={candidate.description ?? formatTableDate(candidate.date)}
                            className="px-3 py-2 rounded-lg border border-border-soft cursor-pointer outline-none flex items-baseline justify-between gap-2 hover:bg-surface-2 focus-visible:ring-1 focus-visible:ring-brand-primary"
                        >
                            <span className="flex flex-col leading-tight min-w-0">
                                <span className="text-sm text-fg-1 truncate">
                                    {candidate.description ?? t`(no description)`}
                                </span>
                                <span className="text-xs text-fg-3 min-w-0">
                                    <AttachMatchLabel match={candidate} />
                                </span>
                            </span>
                            <span className="text-xs font-mono text-fg-2 tabular-nums shrink-0">
                                {formatMoney(candidate.amount, currencyCode, catalog, {
                                    sign: true,
                                })}
                            </span>
                        </ListBoxItem>
                    )}
                </ListBox>
            )}

            <ModalFooter>
                <Button variant="ghost" onPress={onClose}>
                    <Trans>Cancel</Trans>
                </Button>
            </ModalFooter>
        </Modal>
    );
}
