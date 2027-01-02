import { useMemo } from 'react';
import { useLingui } from '@lingui/react/macro';
import { useCounterparties, type Counterparty } from '../api/counterparties';
import type { CounterpartyId } from '../lib/domain';
import { ComboBox, type ComboBoxProps } from './ui/ComboBox';
import type { ComboBoxItem } from './ui/combobox.state';

/** Whether a draft points at an existing Counterparty or names a new one to create on save. */
export type CounterpartyMode = 'existing' | 'new';

type CounterpartySelectProps = {
    value: CounterpartyId | null;
    onChange: (id: CounterpartyId) => void;
    /**
     * A new Counterparty's name that is only created on save. While set, the
     * picker shows it as the selection, marked "(new)".
     */
    pendingName?: string;
} & Pick<
    ComboBoxProps<CounterpartyId | null>,
    | 'onClear'
    | 'onCreate'
    | 'noneLabel'
    | 'label'
    | 'description'
    | 'errorMessage'
    | 'placeholder'
    | 'isDisabled'
    | 'isRequired'
    | 'aria-label'
    | 'name'
    | 'className'
>;

const PENDING_KEY = '__pending__';

const ITEMS_CACHE = new WeakMap<readonly Counterparty[], ComboBoxItem<CounterpartyId>[]>();

// One item list per fetched array, shared by every picker on the screen (an inbox
// page renders one per row).
function itemsFor(counterparties: readonly Counterparty[]): ComboBoxItem<CounterpartyId>[] {
    let items = ITEMS_CACHE.get(counterparties);
    if (!items) {
        items = [...counterparties]
            .sort((a, b) => a.name.localeCompare(b.name))
            .map(c => ({ key: c.id, label: c.name, value: c.id }));
        ITEMS_CACHE.set(counterparties, items);
    }
    return items;
}

const NO_COUNTERPARTIES: readonly Counterparty[] = [];

/**
 * The single counterparty picker, reading the shared `useCounterparties()` cache
 * the way `AccountSelect` reads the accounts.
 */
export function CounterpartySelect({
    value,
    onChange,
    pendingName = '',
    ...props
}: CounterpartySelectProps) {
    const { t } = useLingui();
    const counterparties = useCounterparties().data ?? NO_COUNTERPARTIES;
    const pending = pendingName.trim();

    const items = useMemo<ComboBoxItem<CounterpartyId | null>[]>(() => {
        const existing = itemsFor(counterparties);
        if (pending === '') return existing;
        return [{ key: PENDING_KEY, label: t`${pending} (new)`, value: null }, ...existing];
    }, [counterparties, pending, t]);

    return (
        <ComboBox
            {...props}
            items={items}
            value={pending === '' ? value : null}
            onChange={id => {
                if (id !== null) onChange(id);
            }}
        />
    );
}
