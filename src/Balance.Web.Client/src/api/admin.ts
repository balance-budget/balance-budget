import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { components } from '../lib/api-types.gen';
import { getJson, postJson, postJsonNoContent } from '../lib/http';
import { queryRoots } from './queryKeys';

type WireUser = components['schemas']['UserOutput'];
type WireCreateUser = components['schemas']['CreateUserRequest'];
type WireToken = components['schemas']['ApiTokenOutput'];
type WireCreateToken = components['schemas']['CreateTokenRequest'];
type WireCreatedToken = components['schemas']['CreatedApiTokenOutput'];

export type User = WireUser;
export type Token = WireToken;
export type CreatedToken = WireCreatedToken;

export const adminKeys = {
    all: queryRoots.admin,
    users: () => [...adminKeys.all, 'users'] as const,
    tokens: () => [...adminKeys.all, 'tokens'] as const,
};

export function useUsers() {
    return useQuery({
        queryKey: adminKeys.users(),
        queryFn: ({ signal }) => getJson<WireUser[]>('/api/admin/users', signal, 'list users'),
    });
}

export function useCreateUser() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (request: WireCreateUser) => {
            return postJson<WireUser>('/api/admin/users', request, 'create user');
        },
        onSuccess: () => queryClient.invalidateQueries({ queryKey: adminKeys.users() }),
    });
}

export function useToggleUserActive() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async ({ id, active }: { id: string; active: boolean }) => {
            const action = active ? 'enable' : 'disable';
            await postJsonNoContent(`/api/admin/users/${id}/${action}`, {}, `${action} user`);
        },
        onSuccess: () => queryClient.invalidateQueries({ queryKey: adminKeys.users() }),
    });
}

export function useTokens() {
    return useQuery({
        queryKey: adminKeys.tokens(),
        queryFn: ({ signal }) => getJson<WireToken[]>('/api/admin/tokens', signal, 'list tokens'),
    });
}

export function useCreateToken() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (request: WireCreateToken) => {
            return postJson<WireCreatedToken>('/api/admin/tokens', request, 'create token');
        },
        onSuccess: () => queryClient.invalidateQueries({ queryKey: adminKeys.tokens() }),
    });
}

export function useRevokeToken() {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: async (id: string) => {
            await postJsonNoContent(`/api/admin/tokens/${id}/revoke`, {}, 'revoke token');
        },
        onSuccess: () => queryClient.invalidateQueries({ queryKey: adminKeys.tokens() }),
    });
}
