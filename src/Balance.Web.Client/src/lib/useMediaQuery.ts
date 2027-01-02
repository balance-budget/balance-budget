import { useCallback, useSyncExternalStore } from 'react';

/** Tailwind's `md` breakpoint and up. */
export const MD_UP = '(min-width: 48rem)';

/** Whether a CSS media query currently matches, updated as it changes. */
export function useMediaQuery(query: string): boolean {
    const subscribe = useCallback(
        (onChange: () => void) => {
            const media = window.matchMedia(query);
            media.addEventListener('change', onChange);
            return () => {
                media.removeEventListener('change', onChange);
            };
        },
        [query],
    );
    return useSyncExternalStore(subscribe, () => window.matchMedia(query).matches);
}
