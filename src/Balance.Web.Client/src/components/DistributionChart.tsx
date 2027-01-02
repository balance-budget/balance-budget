import { msg } from '@lingui/core/macro';
import { Trans, useLingui } from '@lingui/react/macro';
import { useMemo, useState } from 'react';
import { Button as AriaButton } from 'react-aria-components';
import { Pie, PieChart, ResponsiveContainer, Tooltip, type TooltipContentProps } from 'recharts';
import { useCurrencyCatalog, type CurrencyCatalog } from '../api/currencies';
import {
    useDistribution,
    type Distribution,
    type DistributionSlice,
    type DistributionType,
} from '../api/reports';
import { cx } from '../lib/cx';
import type { AccountId } from '../lib/domain';
import { formatMoney } from '../lib/money';
import type { ReportPeriod } from '../lib/reportPeriod';
import { chartColorByIndex } from '../lib/visualHints';
import { ChartTooltipShell, ChartTooltipRow } from './ChartTooltip';
import { ErrorState } from './ErrorState';
import { Panel, SectionHead } from './Panel';
import { Breadcrumb, Breadcrumbs } from './ui/Breadcrumbs';
import { Skeleton } from './Skeleton';

type DistributionChartProps = {
    period: ReportPeriod;
    currency: string;
};

type Crumb = { id: AccountId; name: string };

const TYPES = [
    { token: 'expense', label: msg`Expenses` },
    { token: 'income', label: msg`Income` },
] satisfies { token: DistributionType; label: ReturnType<typeof msg> }[];

export function DistributionChart({ period, currency }: DistributionChartProps) {
    const { t, i18n } = useLingui();
    const [type, setType] = useState<DistributionType>('expense');
    const [trail, setTrail] = useState<Crumb[]>([]);
    const parentId = trail.at(-1)?.id ?? null;

    const distribution = useDistribution(type, period, currency, parentId);

    const switchType = (next: DistributionType) => {
        setType(next);
        setTrail([]);
    };

    const drillInto = (slice: DistributionSlice) => {
        if (slice.hasChildren)
            setTrail(prev => [...prev, { id: slice.accountId, name: slice.name }]);
    };

    const jumpTo = (index: number) => {
        // index -1 = root; otherwise keep the trail up to and including index.
        setTrail(prev => (index < 0 ? [] : prev.slice(0, index + 1)));
    };

    const toggle = (
        <div className="flex items-center gap-[6px]">
            {TYPES.map(t => (
                <button
                    key={t.token}
                    type="button"
                    onClick={() => {
                        switchType(t.token);
                    }}
                    className={cx(
                        'px-[10px] py-[5px] rounded-full text-xs font-medium select-none',
                        t.token === type
                            ? 'bg-brand-primary-soft text-brand-primary'
                            : 'text-fg-3 hover:text-fg-1',
                    )}
                >
                    {i18n._(t.label)}
                </button>
            ))}
        </div>
    );

    return (
        <Panel>
            <SectionHead
                title={<Trans>Distribution</Trans>}
                subtitle={<DrillBreadcrumbs type={type} trail={trail} onJump={jumpTo} />}
                action={toggle}
            />
            {distribution.isPending ? (
                <Skeleton className="h-[280px] w-full" />
            ) : distribution.isError ? (
                <ErrorState
                    message={t`Couldn't load the distribution.`}
                    onRetry={() => void distribution.refetch()}
                />
            ) : (
                <DistributionBody
                    data={distribution.data}
                    currency={currency}
                    onDrill={drillInto}
                />
            )}
        </Panel>
    );
}

function DrillBreadcrumbs({
    type,
    trail,
    onJump,
}: {
    type: DistributionType;
    trail: Crumb[];
    onJump: (index: number) => void;
}) {
    const { t } = useLingui();
    const rootLabel = type === 'income' ? t`All income` : t`All expenses`;
    return (
        <Breadcrumbs className="text-sm text-fg-3">
            <Breadcrumb
                isDisabled={trail.length === 0}
                onPress={() => {
                    onJump(-1);
                }}
            >
                {rootLabel}
            </Breadcrumb>
            {trail.map((crumb, i) => (
                <Breadcrumb
                    key={crumb.id}
                    isDisabled={i === trail.length - 1}
                    onPress={() => {
                        onJump(i);
                    }}
                >
                    {crumb.name}
                </Breadcrumb>
            ))}
        </Breadcrumbs>
    );
}

function DistributionBody({
    data,
    currency,
    onDrill,
}: {
    data: Distribution;
    currency: string;
    onDrill: (slice: DistributionSlice) => void;
}) {
    const catalog = useCurrencyCatalog();

    const positive = useMemo(() => data.slices.filter(s => s.amount.amount > 0), [data.slices]);
    const negative = useMemo(() => data.slices.filter(s => s.amount.amount < 0), [data.slices]);
    const positiveTotal = positive.reduce((sum, s) => sum + s.amount.amount, 0);

    // Give each slice a distinct palette hue by position, so the donut reads as
    // separate accounts rather than shades of one color. The donut and the
    // legend read from one map so a row's dot always matches its sector;
    // positives lead (they form the donut), negatives continue the order.
    const colorByAccount = useMemo(() => {
        const map = new Map<AccountId, string>();
        [...positive, ...negative].forEach((s, i) => {
            map.set(s.accountId, chartColorByIndex(i));
        });
        return map;
    }, [positive, negative]);

    const pieData = positive.map(s => {
        const color = colorByAccount.get(s.accountId) ?? chartColorByIndex(0);
        return {
            name: s.name,
            value: s.amount.amount,
            // recharts spreads each datum onto its sector, so per-entry `fill` /
            // `stroke` style the slice — no deprecated <Cell> needed. Like the
            // line charts: a crisp full-opacity edge over a translucent fill.
            fill: color,
            stroke: color,
        };
    });

    if (positive.length === 0 && negative.length === 0) {
        return (
            <div className="h-[280px] flex items-center justify-center text-sm text-fg-3">
                <Trans>No money moved in this period.</Trans>
            </div>
        );
    }

    return (
        <div className="grid gap-5 grid-cols-1 md:grid-cols-[240px_1fr] items-center">
            <div className="relative h-[240px]">
                {pieData.length > 0 ? (
                    <ResponsiveContainer width="100%" height="100%">
                        <PieChart>
                            <Pie
                                data={pieData}
                                dataKey="value"
                                nameKey="name"
                                innerRadius={64}
                                outerRadius={104}
                                // A bit of breathing room between slices, with
                                // softly rounded ends, for a modern segmented look.
                                paddingAngle={3}
                                cornerRadius={3}
                                minAngle={2}
                                // Soften the fill to the same muted intensity as
                                // the translucent line/area fills, with a thin
                                // full-opacity border (per-slice stroke above) so
                                // the donut reads like the line charts.
                                fillOpacity={0.7}
                                strokeWidth={1.5}
                                isAnimationActive={false}
                            />
                            <Tooltip
                                content={
                                    <DistributionTooltip currency={currency} catalog={catalog} />
                                }
                            />
                        </PieChart>
                    </ResponsiveContainer>
                ) : (
                    <div className="h-full flex items-center justify-center text-xs text-fg-3 text-center px-4">
                        <Trans>Net negative this period. See the breakdown.</Trans>
                    </div>
                )}
                {pieData.length > 0 && (
                    <div className="absolute inset-0 flex flex-col items-center justify-center pointer-events-none">
                        <span className="text-xs text-fg-3">
                            <Trans>Total</Trans>
                        </span>
                        <span className="text-base font-semibold text-fg-1">
                            {formatMoney(data.total.amount, currency, catalog, { decimals: false })}
                        </span>
                    </div>
                )}
            </div>

            <div className="flex flex-col">
                {positive.map(s => (
                    <SliceRow
                        key={s.accountId}
                        slice={s}
                        color={colorByAccount.get(s.accountId) ?? chartColorByIndex(0)}
                        share={positiveTotal > 0 ? s.amount.amount / positiveTotal : 0}
                        currency={currency}
                        onDrill={onDrill}
                    />
                ))}
                {negative.length > 0 && (
                    <div className="mt-2 pt-2 border-t border-border-soft flex flex-col gap-1">
                        <span className="text-xs text-fg-3">
                            <Trans>Net negative this period (excluded from the chart)</Trans>
                        </span>
                        {negative.map(s => (
                            <SliceRow
                                key={s.accountId}
                                slice={s}
                                color={colorByAccount.get(s.accountId) ?? chartColorByIndex(0)}
                                share={null}
                                currency={currency}
                                onDrill={onDrill}
                            />
                        ))}
                    </div>
                )}
            </div>
        </div>
    );
}

type DistributionTooltipProps = Partial<TooltipContentProps<number, string>> & {
    currency: string;
    catalog: CurrencyCatalog;
};

function DistributionTooltip({ active, payload, currency, catalog }: DistributionTooltipProps) {
    if (!active || !payload || payload.length === 0) return null;
    return (
        <ChartTooltipShell>
            {payload.map((item, i) => {
                const datum = item.payload as { fill?: string } | undefined;
                return (
                    <ChartTooltipRow
                        key={`${String(item.name ?? '')}:${i}`}
                        color={datum?.fill ?? item.color}
                        name={String(item.name ?? '')}
                        value={formatMoney(Number(item.value) || 0, currency, catalog)}
                    />
                );
            })}
        </ChartTooltipShell>
    );
}

function SliceRow({
    slice,
    color,
    share,
    currency,
    onDrill,
}: {
    slice: DistributionSlice;
    color: string;
    share: number | null;
    currency: string;
    onDrill: (slice: DistributionSlice) => void;
}) {
    const catalog = useCurrencyCatalog();
    const negative = slice.amount.amount < 0;
    const content = (
        <>
            <span className="flex items-center gap-2 min-w-0">
                <span className="w-2.5 h-2.5 rounded-full shrink-0" style={{ background: color }} />
                <span className="text-sm text-fg-1 truncate">{slice.name}</span>
                {slice.hasChildren && <span className="text-xs text-fg-3">›</span>}
            </span>
            <span className="flex items-center gap-3 shrink-0">
                {share !== null && (
                    <span className="text-xs text-fg-3 tabular-nums w-10 text-right">
                        {Math.round(share * 100)}%
                    </span>
                )}
                <span
                    className={cx(
                        'font-mono text-xs tabular-nums',
                        negative ? 'text-danger' : 'text-fg-1',
                    )}
                >
                    {formatMoney(slice.amount.amount, currency, catalog)}
                </span>
            </span>
        </>
    );

    const rowClass =
        'flex items-center justify-between gap-3 py-[7px] border-b border-border-soft last:border-b-0';

    if (slice.hasChildren) {
        return (
            <AriaButton
                onPress={() => {
                    onDrill(slice);
                }}
                className={cx(
                    rowClass,
                    'w-full text-left cursor-pointer rounded-lg px-1 -mx-1 outline-none',
                    'data-[hovered]:bg-surface-2 data-[focus-visible]:ring-1 data-[focus-visible]:ring-brand-primary',
                )}
            >
                {content}
            </AriaButton>
        );
    }
    return <div className={rowClass}>{content}</div>;
}
