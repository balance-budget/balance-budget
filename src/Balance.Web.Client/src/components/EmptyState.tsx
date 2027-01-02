import type { ReactNode } from 'react';

/** What a panel shows when its list or chart has nothing in it yet. */
export function EmptyState({ title, hint }: { title: ReactNode; hint?: ReactNode }) {
    return (
        <div className="py-8 flex flex-col items-center gap-2 text-center">
            <span className="text-sm text-fg-2">{title}</span>
            {hint !== undefined && <span className="text-xs text-fg-3">{hint}</span>}
        </div>
    );
}
