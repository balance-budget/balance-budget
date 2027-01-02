import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import { Activity, type ActivityFilterState } from '../screens/Activity';
import { asAccountId } from '../lib/domain';
import {
    PAGE_Q_DEFAULTS,
    parseDate,
    parsePage,
    parseQ,
    type PageQSearch,
    type SearchInput,
} from '../lib/routeSearch';

type ActivitySearch = PageQSearch & {
    account: string;
    from: string;
    to: string;
};

const DEFAULTS: ActivitySearch = { ...PAGE_Q_DEFAULTS, account: '', from: '', to: '' };

function parseAccountParam(raw: unknown): string {
    return typeof raw === 'string' ? raw : '';
}

export const Route = createFileRoute('/_app/activity')({
    component: function ActivityRoute() {
        const { page, q, account, from, to } = Route.useSearch();
        const navigate = useNavigate({ from: Route.fullPath });
        const filters: ActivityFilterState = {
            account: account === '' ? null : asAccountId(account),
            from,
            to,
        };
        return (
            <Activity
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
                            ...(patch.account !== undefined && { account: patch.account ?? '' }),
                            ...(patch.from !== undefined && { from: patch.from }),
                            ...(patch.to !== undefined && { to: patch.to }),
                        }),
                    });
                }}
            />
        );
    },
    staticData: { title: msg`Activity` },
    validateSearch: (raw: SearchInput<ActivitySearch>): ActivitySearch => ({
        page: parsePage(raw.page),
        q: parseQ(raw.q),
        account: parseAccountParam(raw.account),
        from: parseDate(raw.from),
        to: parseDate(raw.to),
    }),
    search: { middlewares: [stripSearchParams(DEFAULTS)] },
});
