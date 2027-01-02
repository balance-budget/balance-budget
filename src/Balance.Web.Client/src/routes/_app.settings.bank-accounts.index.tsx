import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import { BANK_ACCOUNT_OWNER_FILTERS, type BankAccountOwnerFilter } from '../api/bankAccounts';
import { BankAccounts } from '../screens/BankAccounts';
import { PAGE_Q_DEFAULTS, parsePage, parseQ, type SearchInput } from '../lib/routeSearch';

type Search = { owner: BankAccountOwnerFilter; page: number; q: string };

const DEFAULTS: Search = { ...PAGE_Q_DEFAULTS, owner: 'Mine' };

function isOwner(value: unknown): value is BankAccountOwnerFilter {
    return (
        typeof value === 'string' &&
        (BANK_ACCOUNT_OWNER_FILTERS as readonly string[]).includes(value)
    );
}

export const Route = createFileRoute('/_app/settings/bank-accounts/')({
    component: function BankAccountsRoute() {
        const { owner, page, q } = Route.useSearch();
        const navigate = useNavigate({ from: Route.fullPath });
        return (
            <BankAccounts
                owner={owner}
                page={page}
                q={q}
                onOwnerChange={o => {
                    void navigate({ search: prev => ({ ...prev, owner: o, page: 1 }) });
                }}
                hrefForPage={p => ({
                    from: Route.fullPath,
                    to: '.',
                    search: (prev: Record<string, unknown>) => ({ ...prev, page: p }),
                })}
                onSearchChange={value => {
                    void navigate({
                        search: prev => ({ ...prev, page: 1, q: value }),
                        replace: true,
                    });
                }}
            />
        );
    },
    staticData: { title: msg`Bank accounts` },
    validateSearch: (raw: SearchInput<Search>): Search => ({
        owner: isOwner(raw.owner) ? raw.owner : DEFAULTS.owner,
        page: parsePage(raw.page),
        q: parseQ(raw.q),
    }),
    search: { middlewares: [stripSearchParams(DEFAULTS)] },
});
