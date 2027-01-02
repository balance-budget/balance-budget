import { X } from 'lucide-react';
import type { ComponentProps, ReactNode } from 'react';
import { Trans } from '@lingui/react/macro';
import { Button as AriaButton, Link as AriaLink } from 'react-aria-components';
import { cx } from '../lib/cx';

/**
 * A one-click pick among a few proposals none of which was confident enough to pre-select:
 * a Suggestion's candidate Accounts, a row's Attach matches (ADR-0044). The `ghost` variant is
 * the way out of the proposals (e.g. creating a new entry instead).
 */
const chipStyles = (variant: 'default' | 'ghost') =>
    cx(
        'max-w-full inline-flex items-center gap-1 px-1.5 py-0.5 rounded-md text-xs border cursor-pointer outline-none',
        'focus-visible:ring-1 focus-visible:ring-brand-primary hover:text-fg-1 hover:bg-surface-2',
        'disabled:opacity-60 disabled:cursor-default',
        variant === 'ghost'
            ? 'border-dashed border-border-soft text-fg-3'
            : 'border-border-soft text-fg-2',
    );

/**
 * The proposal the row will act on, in the chip row it was picked from: styled like a selected
 * toggle, with an optional ✕ to go back to the choices.
 */
export function ChosenChip({
    title,
    onClear,
    clearLabel,
    isDisabled = false,
    children,
}: {
    title?: string;
    onClear?: () => void;
    clearLabel?: string;
    isDisabled?: boolean;
    children: ReactNode;
}) {
    return (
        <span
            title={title}
            className="max-w-full inline-flex items-center gap-1 px-1.5 py-0.5 rounded-md text-xs border border-brand-primary/30 bg-brand-primary-soft text-brand-primary"
        >
            {children}
            {onClear && (
                <AriaButton
                    onPress={onClear}
                    isDisabled={isDisabled}
                    aria-label={clearLabel}
                    className="shrink-0 -mr-0.5 p-0.5 rounded cursor-pointer outline-none hover:bg-brand-primary/20 focus-visible:ring-1 focus-visible:ring-brand-primary disabled:opacity-60 disabled:cursor-default"
                >
                    <X size={10} strokeWidth={2.5} aria-hidden="true" />
                </AriaButton>
            )}
        </span>
    );
}

/** The way out of a chip row's proposals to the Counterparty and Account pickers (ADR-0044),
 *  the same for every kind of proposal. */
export function OtherAccountChip({
    onPress,
    isDisabled = false,
}: {
    onPress: () => void;
    isDisabled?: boolean;
}) {
    return (
        <ChoiceChip variant="ghost" onPress={onPress} isDisabled={isDisabled}>
            <Trans>Other account…</Trans>
        </ChoiceChip>
    );
}

/** A chip that navigates instead of picking, for a proposal reviewed on another page. */
export function ChoiceChipLink({
    href,
    children,
}: {
    href: ComponentProps<typeof AriaLink>['href'];
    children: ReactNode;
}) {
    return (
        <AriaLink href={href} className={chipStyles('default')}>
            {children}
        </AriaLink>
    );
}

export function ChoiceChip({
    onPress,
    isDisabled = false,
    variant = 'default',
    title,
    'aria-label': ariaLabel,
    children,
}: {
    onPress: () => void;
    isDisabled?: boolean;
    variant?: 'default' | 'ghost';
    title?: string;
    'aria-label'?: string;
    children: ReactNode;
}) {
    return (
        <AriaButton
            onPress={onPress}
            isDisabled={isDisabled}
            aria-label={ariaLabel}
            className={chipStyles(variant)}
        >
            {title !== undefined ? (
                <span className="inline-flex items-center gap-1 min-w-0" title={title}>
                    {children}
                </span>
            ) : (
                children
            )}
        </AriaButton>
    );
}
