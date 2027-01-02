import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import { Activity, type ActivityFilterState } from '../screens/Activity';
import { asAccountId } from '../lib/domain';
import {
    PAGE_Q_DEFAULTS,
    parseDate,
    parsePage,
    parseString,
    type PageQSearch,
    type SearchInput,
} from '../lib/routeSearch';

type ActivitySearch = PageQSearch & {
    account: string;
    from: string;
    to: string;
};

const DEFAULTS: ActivitySearch = { ...PAGE_Q_DEFAULTS, account: '', from: '', to: '' };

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
        q: parseString(raw.q),
        account: parseString(raw.account),
        from: parseDate(raw.from),
        to: parseDate(raw.to),
    }),
    search: { middlewares: [stripSearchParams(DEFAULTS)] },
});
