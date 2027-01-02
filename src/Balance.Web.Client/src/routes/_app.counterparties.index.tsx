import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import { Counterparties } from '../screens/Counterparties';
import {
    PAGE_Q_DEFAULTS,
    parsePage,
    parseQ,
    type PageQSearch,
    type SearchInput,
} from '../lib/routeSearch';

export const Route = createFileRoute('/_app/counterparties/')({
    component: function CounterpartiesRoute() {
        const { page, q } = Route.useSearch();
        const navigate = useNavigate({ from: Route.fullPath });
        return (
            <Counterparties
                page={page}
                q={q}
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
    staticData: { title: msg`Counterparties` },
    validateSearch: (raw: SearchInput<PageQSearch>): PageQSearch => ({
        page: parsePage(raw.page),
        q: parseQ(raw.q),
    }),
    search: { middlewares: [stripSearchParams(PAGE_Q_DEFAULTS)] },
});
