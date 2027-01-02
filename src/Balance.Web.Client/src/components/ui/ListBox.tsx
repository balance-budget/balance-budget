import {
    Collection,
    Header,
    ListBox as AriaListBox,
    ListBoxItem,
    type ListBoxItemProps,
    type ListBoxProps,
    ListBoxSection,
    type SectionProps,
} from 'react-aria-components';
import { composeTailwindRenderProps } from './compose';

/** Scrolling option list used inside Select/ComboBox popovers. */
export function DropdownListBox<T extends object>(props: ListBoxProps<T>) {
    return (
        <AriaListBox
            {...props}
            className={composeTailwindRenderProps(
                props.className,
                'outline-none max-h-64 overflow-y-auto',
            )}
        />
    );
}

/** A single option row; the focused row takes the brand highlight. */
export function DropdownItem(props: ListBoxItemProps) {
    return (
        <ListBoxItem
            {...props}
            className={composeTailwindRenderProps(
                props.className,
                'px-3 py-2 cursor-pointer flex items-center gap-2 text-sm text-fg-1 outline-none ' +
                    'focus:bg-brand-primary-soft focus:text-brand-primary ' +
                    'disabled:opacity-60',
            )}
        />
    );
}

export type DropdownSectionProps<T> = SectionProps<T> & {
    title: string;
    items?: Iterable<T>;
};

/** Grouped options under an uppercase micro-header. */
export function DropdownSection<T extends object>({
    title,
    items,
    children,
    ...props
}: DropdownSectionProps<T>) {
    return (
        <ListBoxSection {...props}>
            <Header className="px-3 py-1 text-xs text-fg-3 uppercase tracking-wider bg-surface-2 border-b border-border-soft">
                {title}
            </Header>
            <Collection items={items}>{children}</Collection>
        </ListBoxSection>
    );
}
