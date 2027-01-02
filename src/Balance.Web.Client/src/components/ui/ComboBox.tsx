import { ChevronDown, Plus } from 'lucide-react';
import { useContext, useEffect, useMemo, useRef, useState, type RefObject } from 'react';
import {
    Button,
    ComboBox as AriaComboBox,
    ComboBoxStateContext,
    Input,
    type Key,
    ListLayout,
    Virtualizer,
} from 'react-aria-components';
import { useLingui } from '@lingui/react/macro';
import { cx } from '../../lib/cx';
import { Description, FieldError, Label } from './field';
import { DropdownItem, DropdownListBox, DropdownSection } from './ListBox';
import { Popover } from './Popover';
import { groupStyles } from './styles';
import { groupBuckets, matchesQuery, type ComboBoxItem } from './combobox.state';

/** Sentinel option ids — never collide with item keys (which are entity ids). */
const NONE_KEY = '__none__';
const CREATE_KEY = '__create__';

// Only the options in view are mounted, so long lists (every counterparty or
// account) stay fast to open, scroll, and filter. Fixed sizes skip per-row
// measuring; they match DropdownItem (py-2 + one text-sm line) and the
// DropdownSection header (py-1 + one text-xs line + border).
const LIST_LAYOUT_OPTIONS = { rowSize: 36, headingSize: 25 };

export type ComboBoxProps<T> = {
    items: readonly ComboBoxItem<T>[];
    value: T | null;
    /** Selecting a real item. Always called with `item.value`. */
    onChange: (value: T) => void;
    /** Selecting the "── None …" sentinel. Required when `noneLabel` is set. */
    onClear?: () => void;
    /** When set and no exact label match exists for the typed text, renders a
     *  "Create '<typed>'" sentinel as the last option; selecting it calls this
     *  with the trimmed typed text. */
    onCreate?: (typed: string) => void;
    /** When set, renders a "── None …" sentinel as the first option. */
    noneLabel?: string;
    /** Overrides the create-sentinel label. Defaults to `Create '<typed>'`. */
    createLabel?: (typed: string) => string;
    /** Optional preferred group order for grouped pickers. */
    groupOrder?: readonly string[];
    /** Optional human-readable labels per group (e.g. {Expense: 'Expenses'}).
     *  Defaults to the raw group key when missing. */
    groupLabels?: Record<string, string>;
    label?: string;
    description?: string;
    errorMessage?: string;
    placeholder?: string;
    isDisabled?: boolean;
    /** Blocks submit with no selection. */
    isRequired?: boolean;
    /** Names the field for screen readers when it has no visible `label`. */
    'aria-label'?: string;
    /** Field name for React Aria Form `validationErrors`. */
    name?: string;
    className?: string;
    /** Minimum width (px) for the open listbox, letting it grow wider than the
     *  trigger when options are long (e.g. deep account paths). Capped to the
     *  viewport by React Aria. */
    listboxMinWidth?: number;
};

/**
 * The shared typeahead picker, built on React Aria's ComboBox (ADR-0024).
 * Filtering happens here (against `searchText`) rather than in React Aria so
 * the option rows can render rich nodes while matching on more than what's
 * displayed; sentinel rows ("None", "Create") are plain options with
 * reserved ids.
 */
export function ComboBox<T>({
    items,
    value,
    onChange,
    onClear,
    onCreate,
    noneLabel,
    createLabel,
    groupOrder,
    groupLabels,
    label,
    description,
    errorMessage,
    placeholder,
    isDisabled,
    isRequired,
    'aria-label': ariaLabel,
    name,
    className,
    listboxMinWidth,
}: ComboBoxProps<T>) {
    const { t } = useLingui();
    const selectedItem = useMemo(() => items.find(i => i.value === value) ?? null, [items, value]);
    const selectedLabel = selectedItem?.label ?? '';

    // Fully-controlled input text. React Aria writes the committed/reverted
    // text back through onInputChange, so the input always shows the selection
    // when closed; while it still matches the selection the list is unfiltered
    // (opening shows every option, not just the current one).
    const [typed, setTyped] = useState(selectedLabel);
    const [lastLabel, setLastLabel] = useState(selectedLabel);
    if (selectedLabel !== lastLabel) {
        // External selection change (form reset, parent state) — resync.
        setLastLabel(selectedLabel);
        setTyped(selectedLabel);
    }

    const query = typed === selectedLabel ? '' : typed;

    // React Aria builds the option collection even while the list is closed, so a
    // screen with many pickers (an inbox row each) would build every option list
    // up front. Until the picker is first focused or opened, the collection holds
    // only the selected item, which React Aria needs to resolve the input text.
    const [activated, setActivated] = useState(false);
    const filtered = useMemo(() => {
        if (!activated) return selectedItem ? [selectedItem] : [];
        return items.filter(item => matchesQuery(item.searchText ?? item.label, query));
    }, [activated, selectedItem, items, query]);
    const buckets = useMemo(() => groupBuckets(filtered, groupOrder), [filtered, groupOrder]);

    const trimmed = query.trim();
    // Quote the typed text via a value, not inside the message: ICU MessageFormat
    // treats single quotes as escapes, so `Create '{x}'` would render the
    // placeholder literally (ADR-0022).
    const quotedQuery = `'${trimmed}'`;
    const createText =
        onCreate !== undefined &&
        trimmed.length > 0 &&
        !items.some(i => i.label.toLowerCase() === trimmed.toLowerCase())
            ? (createLabel?.(trimmed) ?? t`Create ${quotedQuery}`)
            : null;

    const menuRef = useRef<{ close: () => void } | null>(null);
    // close() makes React Aria commit the pending value, which fires this
    // handler again — the flag breaks that cycle (close → commit → close → …).
    const committing = useRef(false);

    function commit(key: Key | null) {
        if (committing.current) return;
        if (key === null || key === NONE_KEY || key === CREATE_KEY) return;
        const item = items.find(i => i.key === key);
        if (item) onChange(item.value);
        // With a mocked/lagging parent the controlled `value` may not change,
        // in which case React Aria would keep the menu open — close explicitly.
        committing.current = true;
        try {
            menuRef.current?.close();
        } finally {
            committing.current = false;
        }
    }

    // Sentinel rows act, they never become the selection (the parent maps
    // them to null / a new entity) — the documented onAction pattern.
    function actOn(callback: () => void) {
        callback();
        setTyped(selectedLabel);
        menuRef.current?.close();
    }

    return (
        <AriaComboBox
            aria-label={ariaLabel}
            name={name}
            isDisabled={isDisabled}
            isRequired={isRequired}
            menuTrigger="focus"
            defaultFilter={() => true}
            value={selectedItem?.key ?? null}
            onChange={commit}
            inputValue={typed}
            onInputChange={setTyped}
            onFocus={() => {
                setActivated(true);
            }}
            onOpenChange={isOpen => {
                if (isOpen) setActivated(true);
            }}
            // Lets the first open go ahead while the deferred collection is still
            // near-empty; the full list renders on the same update.
            allowsEmptyCollection={!activated}
            className={cx('group flex flex-col gap-1', className)}
        >
            <MenuStateBridge menuRef={menuRef} />
            {label !== undefined && <Label>{label}</Label>}
            <div className={cx(groupStyles, 'group-invalid:border-danger')}>
                <Input
                    placeholder={placeholder}
                    className="h-full flex-1 min-w-0 px-3 bg-transparent outline-none disabled:opacity-60"
                />
                <Button className="px-2 self-stretch text-fg-3 outline-none cursor-pointer hover:text-fg-1 focus-visible:text-fg-1 disabled:opacity-60">
                    <ChevronDown size={14} aria-hidden="true" />
                </Button>
            </div>
            {description !== undefined && <Description>{description}</Description>}
            <FieldError>{errorMessage}</FieldError>
            <Popover
                className="max-w-(--available-width)"
                style={
                    listboxMinWidth === undefined
                        ? { minWidth: 'var(--trigger-width)' }
                        : { minWidth: `max(var(--trigger-width), ${listboxMinWidth.toString()}px)` }
                }
            >
                <Virtualizer layout={ListLayout} layoutOptions={LIST_LAYOUT_OPTIONS}>
                    <DropdownListBox>
                        {noneLabel !== undefined && (
                            <DropdownItem
                                id={NONE_KEY}
                                textValue={noneLabel}
                                className="italic text-fg-3"
                                onAction={() => {
                                    actOn(() => onClear?.());
                                }}
                            >
                                <span className="truncate">{noneLabel}</span>
                            </DropdownItem>
                        )}
                        {buckets.map(bucket =>
                            bucket.group === undefined ? (
                                bucket.items.map(item => <OptionRow key={item.key} item={item} />)
                            ) : (
                                <DropdownSection
                                    key={bucket.group}
                                    id={bucket.group}
                                    title={groupLabels?.[bucket.group] ?? bucket.group}
                                >
                                    {bucket.items.map(item => (
                                        <OptionRow key={item.key} item={item} />
                                    ))}
                                </DropdownSection>
                            ),
                        )}
                        {createText !== null && (
                            <DropdownItem
                                id={CREATE_KEY}
                                textValue={createText}
                                className="text-brand-primary"
                                onAction={() => {
                                    actOn(() => onCreate?.(trimmed));
                                }}
                            >
                                <Plus size={12} strokeWidth={2} aria-hidden="true" />
                                <span className="truncate">{createText}</span>
                            </DropdownItem>
                        )}
                    </DropdownListBox>
                </Virtualizer>
            </Popover>
        </AriaComboBox>
    );
}

/** Exposes the ComboBox's close() to the commit handler above. */
function MenuStateBridge({ menuRef }: { menuRef: RefObject<{ close: () => void } | null> }) {
    const state = useContext(ComboBoxStateContext);
    useEffect(() => {
        menuRef.current = state;
    }, [menuRef, state]);
    return null;
}

function OptionRow<T>({ item }: { item: ComboBoxItem<T> }) {
    return (
        <DropdownItem id={item.key} textValue={item.label}>
            <span className="truncate">{item.render ?? item.label}</span>
        </DropdownItem>
    );
}
