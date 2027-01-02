import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import type { RegisterStatusFilter } from '../api/register';
import { AccountDetail, type RegisterFilterState } from '../screens/AccountDetail';
import { asAccountId } from '../lib/domain';
import {
    PAGE_Q_DEFAULTS,
    parseDate,
    parsePage,
    parseQ,
    type PageQSearch,
    type SearchInput,
} from '../lib/routeSearch';

const STATUS_VALUES: readonly RegisterStatusFilter[] = ['Uncleared', 'Cleared', 'Reconciled'];

type RegisterSearch = PageQSearch & {
    posted: string;
    counter: string;
    from: string;
    to: string;
    status: RegisterStatusFilter;
};

const DEFAULTS: RegisterSearch = {
    ...PAGE_Q_DEFAULTS,
    posted: '',
    counter: '',
    from: '',
    to: '',
    status: '',
};

function parseAccountParam(raw: unknown): string {
    return typeof raw === 'string' ? raw : '';
}

function parseStatus(raw: unknown): RegisterStatusFilter {
    return STATUS_VALUES.find(s => s === raw) ?? '';
}

export const Route = createFileRoute('/_app/accounts/$id')({
    component: function AccountDetailRoute() {
        const { id } = Route.useParams();
        const { page, q, posted, counter, from, to, status } = Route.useSearch();
        const navigate = useNavigate({ from: Route.fullPath });
        const filters: RegisterFilterState = {
            posted: posted === '' ? null : asAccountId(posted),
            counter: counter === '' ? null : asAccountId(counter),
            from,
            to,
            status,
        };
        return (
            <AccountDetail
                id={asAccountId(id)}
                page={page}
                q={q}
                filters={filters}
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
                onFiltersChange={patch => {
                    void navigate({
                        search: prev => ({
                            ...prev,
                            page: 1,
                            ...(patch.posted !== undefined && { posted: patch.posted ?? '' }),
                            ...(patch.counter !== undefined && { counter: patch.counter ?? '' }),
                            ...(patch.from !== undefined && { from: patch.from }),
                            ...(patch.to !== undefined && { to: patch.to }),
                            ...(patch.status !== undefined && { status: patch.status }),
                        }),
                    });
                }}
            />
        );
    },
    staticData: { title: msg`Account` },
    validateSearch: (raw: SearchInput<RegisterSearch>): RegisterSearch => ({
        page: parsePage(raw.page),
        q: parseQ(raw.q),
        posted: parseAccountParam(raw.posted),
        counter: parseAccountParam(raw.counter),
        from: parseDate(raw.from),
        to: parseDate(raw.to),
        status: parseStatus(raw.status),
    }),
    search: { middlewares: [stripSearchParams(DEFAULTS)] },
});
