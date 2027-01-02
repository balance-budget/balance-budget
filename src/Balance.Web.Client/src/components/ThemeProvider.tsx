import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { useCurrentUser, useUpdatePreferences } from '../api/auth';
import {
    applyResolvedTheme,
    isThemePreference,
    PREFERS_DARK_QUERY,
    readStoredPreference,
    resolveTheme,
    writeStoredPreference,
    type ResolvedTheme,
    type ThemePreference,
} from '../lib/theme';
import { useMediaQuery } from '../lib/useMediaQuery';

type ThemeContextValue = {
    /** The durable tri-state choice. */
    preference: ThemePreference;
    /** What the DOM is actually rendering. */
    resolved: ResolvedTheme;
    /** Set the preference; persists locally and (when signed in) server-side. */
    setPreference: (preference: ThemePreference) => void;
    /** Topbar quick action: flip to the explicit opposite of the resolved theme. */
    toggle: () => void;
};

const ThemeContext = createContext<ThemeContextValue | null>(null);

/**
 * Single owner of theme state (ADR-0031). Holds the preference, derives the
 * resolved theme from it and the OS setting, keeps the DOM `.dark` class + meta
 * theme-color and localStorage in sync, and pushes changes to the server. The
 * server is the source of truth and wins once per signed-in user on load
 * (cross-device reconcile); after that the provider is authoritative.
 */
export function ThemeProvider({ children }: { children: React.ReactNode }) {
    const { data: user } = useCurrentUser();
    const { mutate: savePreferences } = useUpdatePreferences();

    const [preference, setPreferenceState] = useState<ThemePreference>(readStoredPreference);
    const prefersDark = useMediaQuery(PREFERS_DARK_QUERY);
    const resolved = resolveTheme(preference, prefersDark);

    // Adopt the server's preference once per signed-in user. Later changes are
    // local and pushed outward, so a stale echo before the save round-trips
    // cannot revert them.
    const [reconciledUserId, setReconciledUserId] = useState<string | null>(null);
    const userId = user?.id ?? null;
    if (userId !== reconciledUserId) {
        setReconciledUserId(userId);
        if (user && isThemePreference(user.theme)) setPreferenceState(user.theme);
    }

    useEffect(() => {
        applyResolvedTheme(resolved);
    }, [resolved]);

    useEffect(() => {
        writeStoredPreference(preference);
    }, [preference]);

    const setPreference = useCallback(
        (next: ThemePreference) => {
            setPreferenceState(next);
            if (user) {
                // PUT is replace-semantics — resend the other prefs so they survive.
                savePreferences({
                    language: user.language,
                    dateFormat: user.dateFormat,
                    numberFormat: user.numberFormat,
                    theme: next,
                });
            }
        },
        [savePreferences, user],
    );

    const value = useMemo<ThemeContextValue>(
        () => ({
            preference,
            resolved,
            setPreference,
            toggle: () => {
                setPreference(resolved === 'dark' ? 'light' : 'dark');
            },
        }),
        [preference, resolved, setPreference],
    );

    return <ThemeContext value={value}>{children}</ThemeContext>;
}

// eslint-disable-next-line react-refresh/only-export-components -- the hook lives alongside its provider; splitting would just trade a refresh hint for an extra file.
export function useTheme(): ThemeContextValue {
    const value = useContext(ThemeContext);
    if (!value) throw new Error('useTheme must be used within a ThemeProvider');
    return value;
}
