import { msg } from '@lingui/core/macro';
import { createFileRoute, useNavigate } from '@tanstack/react-router';
import { Counterparties } from '../screens/Counterparties';
import { parsePage, parseQ, type PageQSearch } from '../lib/routeSearch';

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
    validateSearch: (raw: Record<string, unknown>): PageQSearch => ({
        page: parsePage(raw.page),
        q: parseQ(raw.q),
    }),
});
