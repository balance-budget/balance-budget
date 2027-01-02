import type { ReactNode } from 'react';
import { Button as AriaButton } from 'react-aria-components';
import { cx } from '../lib/cx';

/**
 * A one-click pick among a few proposals none of which was confident enough to pre-select:
 * a Suggestion's candidate Accounts, a row's Attach matches (ADR-0044). The `ghost` variant is
 * the way out of the proposals (e.g. creating a new entry instead).
 */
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
            className={cx(
                'max-w-full inline-flex items-center gap-1 px-1.5 py-0.5 rounded-md text-xs border cursor-pointer outline-none',
                'focus-visible:ring-1 focus-visible:ring-brand-primary hover:text-fg-1 hover:bg-surface-2',
                'disabled:opacity-60 disabled:cursor-default',
                variant === 'ghost'
                    ? 'border-dashed border-border-soft text-fg-3'
                    : 'border-border-soft text-fg-2',
            )}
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
