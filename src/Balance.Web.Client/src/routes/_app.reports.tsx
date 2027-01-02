import { msg } from '@lingui/core/macro';
import { createFileRoute, stripSearchParams, useNavigate } from '@tanstack/react-router';
import { Insights } from '../screens/Insights';
import { defaultPeriod } from '../lib/reportPeriod';
import { DEFAULT_CURRENCY } from '../lib/money';
import { parseDate, type SearchInput } from '../lib/routeSearch';

type InsightsSearch = { from: string; to: string; currency: string };

export const Route = createFileRoute('/_app/reports')({
    component: function ReportsRoute() {
        const { from, to, currency } = Route.useSearch();
        const navigate = useNavigate({ from: Route.fullPath });
        return (
            <Insights
                period={{ from, to }}
                currency={currency}
                onPeriodChange={period => {
                    void navigate({
                        search: prev => ({ ...prev, from: period.from, to: period.to }),
                    });
                }}
                onCurrencyChange={next => {
                    void navigate({ search: prev => ({ ...prev, currency: next }) });
                }}
            />
        );
    },
    staticData: { title: msg`Insights` },
    validateSearch: (raw: SearchInput<InsightsSearch>): InsightsSearch => {
        const fallback = defaultPeriod();
        return {
            from: parseDate(raw.from) || fallback.from,
            to: parseDate(raw.to) || fallback.to,
            currency: typeof raw.currency === 'string' ? raw.currency : DEFAULT_CURRENCY,
        };
    },
    search: { middlewares: [stripSearchParams({ currency: DEFAULT_CURRENCY })] },
});
