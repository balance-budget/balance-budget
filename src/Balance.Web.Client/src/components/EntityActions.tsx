import type { ReactNode } from 'react';
import { Trans } from '@lingui/react/macro';
import { Icon } from './Icon';
import { Button } from './ui/Button';

/**
 * The Edit and Delete actions a detail screen carries on its first panel's header.
 * Actions specific to the entity go in `children`, before the pair.
 */
export function EntityActions({
    onEdit,
    onDelete,
    children,
}: {
    onEdit: () => void;
    onDelete: () => void;
    children?: ReactNode;
}) {
    return (
        <div className="flex items-center gap-2 shrink-0">
            {children}
            <Button variant="ghost" onPress={onEdit}>
                <Icon name="pencil" size={14} strokeWidth={2} />
                <Trans>Edit</Trans>
            </Button>
            <Button variant="ghost" onPress={onDelete} className="data-[hovered]:text-danger">
                <Icon name="trash" size={14} strokeWidth={2} />
                <Trans>Delete</Trans>
            </Button>
        </div>
    );
}
