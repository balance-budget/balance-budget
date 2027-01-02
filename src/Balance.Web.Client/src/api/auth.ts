import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { components } from '../lib/api-types.gen';
import { ApiError, getJson, postJson, putJson, refreshAntiforgeryToken } from '../lib/http';
import { queryRoots } from './queryKeys';

type WireCurrentUser = components['schemas']['CurrentUserResponse'];
type WireLoginRequest = components['schemas']['LoginRequest'];
type WireSetupRequest = components['schemas']['SetupRequest'];
type WireUpdatePreferences = components['schemas']['UpdateUserPreferencesRequest'];

export type CurrentUser = {
    id: string;
    email: string;
    displayName: string;
    authScheme: string;
    // Display preferences (ADR-0022); null means "use the default".
    language: string | null;
    dateFormat: string | null;
    numberFormat: string | null;
    theme: string | null;
};

export const authKeys = {
    all: queryRoots.auth,
    me: () => [...authKeys.all, 'me'] as const,
};

function toCurrentUser(wire: WireCurrentUser): CurrentUser {
    return {
        id: wire.id,
        email: wire.email,
        displayName: wire.displayName,
        authScheme: wire.authScheme,
        language: wire.language,
        dateFormat: wire.dateFormat,
        numberFormat: wire.numberFormat,
        theme: wire.theme,
    };
}

/**
 * The signed-in user, or null when signed out. Shared by `useCurrentUser` and the
 * router's authentication guard. The fetch ignores the abort signal: the guard awaits
 * the same fetch, and cancelling it when a component unmounts would reject the guard.
 */
export const currentUserQuery = queryOptions({
    queryKey: authKeys.me(),
    queryFn: async () => {
        try {
            const wire = await getJson<WireCurrentUser>(
                '/api/auth/me',
                undefined,
                'fetch current user',
            );
            return toCurrentUser(wire);
        } catch (err) {
            if (err instanceof ApiError && err.status === 401) return null;
            throw err;
        }
    },
    staleTime: 60_000,
    retry: false,
});

export function useCurrentUser() {
    return useQuery(currentUserQuery);
}

export function useLogin() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (request: WireLoginRequest) => {
            await postJson('/api/auth/login', request, 'log in');
            // Identity changed — the antiforgery token cached before login is now invalid.
            await refreshAntiforgeryToken();
        },
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: authKeys.me() });
        },
    });
}

export function useLogout() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async () => {
            await postJson('/api/auth/logout', {}, 'log out');
        },
        onSuccess: () => {
            queryClient.setQueryData(authKeys.me(), null);
            queryClient.clear();
        },
    });
}

export function useUpdatePreferences() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (request: WireUpdatePreferences) => {
            await putJson('/api/auth/me/preferences', request, 'save preferences');
        },
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: authKeys.me() });
        },
    });
}

export function useSetup() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (request: WireSetupRequest) => {
            await postJson('/api/auth/setup', request, 'set up');
            await refreshAntiforgeryToken();
        },
        onSuccess: async () => {
            await queryClient.invalidateQueries({ queryKey: authKeys.me() });
        },
    });
}
