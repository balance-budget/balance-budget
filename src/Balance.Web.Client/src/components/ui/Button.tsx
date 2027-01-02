import {
    Button as AriaButton,
    type ButtonProps as AriaButtonProps,
    Link as AriaLink,
    type LinkProps as AriaLinkProps,
} from 'react-aria-components';
import { composeTailwindRenderProps } from './compose';

export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger';

const BASE =
    'inline-flex h-9 items-center justify-center gap-1.5 px-3 rounded-lg text-sm font-medium whitespace-nowrap cursor-pointer ' +
    'outline-none focus-visible:ring-1 focus-visible:ring-brand-primary ' +
    'disabled:opacity-60 disabled:cursor-default';

const VARIANT: Record<ButtonVariant, string> = {
    primary:
        'text-white bg-brand-primary hover:bg-brand-primary-dark pressed:bg-brand-primary-dark',
    secondary:
        'text-fg-2 bg-surface-2 border border-border-soft hover:text-fg-1 hover:bg-surface-3 pressed:bg-surface-3',
    ghost: 'text-fg-2 hover:text-fg-1 hover:bg-surface-2 pressed:bg-surface-2',
    danger: 'text-white bg-danger hover:bg-danger pressed:bg-danger-strong',
};

const buttonStyles = (variant: ButtonVariant) => `${BASE} ${VARIANT[variant]}`;

export type ButtonProps = AriaButtonProps & {
    variant?: ButtonVariant;
};

export function Button({ variant = 'secondary', ...props }: ButtonProps) {
    return (
        <AriaButton
            {...props}
            className={composeTailwindRenderProps(props.className, buttonStyles(variant))}
        />
    );
}

export type ButtonLinkProps = AriaLinkProps & {
    variant?: ButtonVariant;
};

/** A link that navigates (ADR-0040) dressed as a button, e.g. a "New …" call to action. */
export function ButtonLink({ variant = 'secondary', ...props }: ButtonLinkProps) {
    return (
        <AriaLink
            {...props}
            className={composeTailwindRenderProps(props.className, buttonStyles(variant))}
        />
    );
}

/** Bare icon button — used for field adornments and modal close affordances. */
export function IconButton(props: AriaButtonProps) {
    return (
        <AriaButton
            {...props}
            className={composeTailwindRenderProps(
                props.className,
                'inline-flex items-center justify-center p-1 rounded-lg text-fg-3 outline-none ' +
                    'hover:text-fg-1 hover:bg-surface-2 ' +
                    'focus-visible:ring-1 focus-visible:ring-brand-primary disabled:opacity-60',
            )}
        />
    );
}
