import { useQuery } from '@tanstack/react-query';
import type { ToOptions } from '@tanstack/react-router';
import type { components } from '../lib/api-types.gen';
import { accountIndexFor, type AccountIndex } from '../lib/accountTree';
import { type AccountId, type AccountType, type Horizon, asAccountId } from '../lib/domain';
import { getJson } from '../lib/http';
import { toMoney, type Money } from '../lib/money';
import { createResourceCrud } from '../lib/resourceApi';
import { queryRoots } from './queryKeys';

type WireAccount = components['schemas']['AccountOutput'];
type WirePagedAccounts = components['schemas']['PagedOutputOfAccountOutput'];
type WireBankAccountSummary = components['schemas']['BankAccountSummaryOutput'];
type WireCreateRequest = components['schemas']['CreateAccountRequest'];
type WireUpdateInput = components['schemas']['UpdateAccountInput'];

export type { Money };

export type BankAccountSummary = {
    iban: string | null;
    accountNumber: string | null;
    bic: string | null;
    bankName: string | null;
};

export type Account = {
    id: AccountId;
    name: string;
    code: string;
    type: AccountType;
    currencyCode: string;
    /** A leaf that journal lines may reference directly; false for a non-postable roll-up account. */
    isPostable: boolean;
    /** Counts toward liquid net worth — false for the illiquid world (house, mortgage, pension).
     *  Only meaningful on Asset/Liability accounts; other types carry the default true. */
    isLiquid: boolean;
    /** When the holder expects to draw on this money — drives the dashboard's tiered balance
     *  charts (ADR-0030). Only meaningful on Asset/Liability accounts. */
    horizon: Horizon;
    /** Parent in the chart-of-accounts tree, or null for a root account (ADR-0019). */
    parentId: AccountId | null;
    /** User-chosen avatar icon name, or null to inherit the AccountType default. */
    icon: string | null;
    balance: Money;
    bankAccount: BankAccountSummary | null;
};

export const accountsKeys = {
    all: queryRoots.accounts,
    list: () => [...accountsKeys.all, 'list'] as const,
    detail: (id: AccountId) => [...accountsKeys.all, 'detail', id] as const,
};

async function fetchAccounts(signal: AbortSignal): Promise<WireAccount[]> {
    const wire = await getJson<WirePagedAccounts>('/api/accounts', signal, 'load accounts');
    return wire.items;
}

function toBankAccountSummary(wire: WireBankAccountSummary | null): BankAccountSummary | null {
    if (wire === null) {
        return null;
    }
    return {
        iban: wire.iban,
        accountNumber: wire.accountNumber,
        bic: wire.bic,
        bankName: wire.bankName,
    };
}

function toAccount(wire: WireAccount): Account {
    return {
        id: asAccountId(wire.id),
        name: wire.name,
        code: wire.code,
        type: wire.accountType,
        currencyCode: wire.currencyCode,
        isPostable: wire.isPostable,
        isLiquid: wire.isLiquid,
        horizon: wire.horizon,
        parentId: wire.parentAccountId === null ? null : asAccountId(wire.parentAccountId),
        icon: wire.iconName,
        balance: toMoney(wire.balance, wire.currencyCode),
        bankAccount: toBankAccountSummary(wire.bankAccount),
    };
}

export function useAccounts() {
    return useQuery({
        queryKey: accountsKeys.list(),
        queryFn: async ({ signal }) => {
            const wire = await fetchAccounts(signal);
            return wire.map(toAccount);
        },
    });
}

/** The shared id→Account index over the cached chart of accounts — empty until the
 *  query resolves. Read this instead of building a local `Map` per screen. */
export function useAccountIndex(): AccountIndex {
    const { data } = useAccounts();
    return accountIndexFor(data ?? EMPTY_ACCOUNTS);
}

// A stable identity, so the index cache hits while the query is still pending.
const EMPTY_ACCOUNTS: readonly Account[] = [];

const crud = createResourceCrud<
    WireAccount,
    Account,
    WireCreateRequest,
    WireUpdateInput,
    AccountId
>({
    basePath: '/api/accounts',
    label: 'account',
    allKey: accountsKeys.all,
    detailKey: accountsKeys.detail,
    toView: toAccount,
});

export const useAccount = crud.useDetail;
export const useCreateAccount = crud.useCreate;
export const useUpdateAccount = crud.useUpdate;
export const useDeleteAccount = crud.useDelete;

/** Linked bank identifier for an Account row — IBAN if present, otherwise the
 *  account number, or null when nothing's linked. Returned verbatim; consumers
 *  rely on CSS `truncate` to fit constrained layouts (e.g. the sidebar). */
export function accountIdentifier(account: Account): string | null {
    return account.bankAccount?.iban ?? account.bankAccount?.accountNumber ?? null;
}

/** Link target for an Account's register page. Shared because the route requires
 *  every filter key up front, and four surfaces (both account trees, the launcher,
 *  the breadcrumb) would otherwise each repeat the same defaults. */
export function accountRegisterLink(id: AccountId | string) {
    return {
        to: '/accounts/$id',
        params: { id: String(id) },
        search: { page: 1, q: '', posted: '', counter: '', from: '', to: '', status: '' },
    } as const satisfies ToOptions;
}
