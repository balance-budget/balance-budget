import type { MessageDescriptor } from '@lingui/core';
import { msg } from '@lingui/core/macro';
import { Link, Outlet, createFileRoute, type LinkProps } from '@tanstack/react-router';
import { useLingui } from '@lingui/react/macro';

const SUB_NAV: { to: LinkProps['to']; label: MessageDescriptor }[] = [
    { to: '/settings/bank-accounts', label: msg`Bank accounts` },
    { to: '/settings/currencies', label: msg`Currencies` },
    { to: '/settings/users', label: msg`Users` },
    { to: '/settings/tokens', label: msg`API tokens` },
    { to: '/settings/preferences', label: msg`Preferences` },
];

export const Route = createFileRoute('/_app/settings')({
    component: function SettingsLayout() {
        const { i18n } = useLingui();
        return (
            <div className="flex flex-col md:flex-row gap-6 min-h-0">
                <nav className="w-full md:w-48 md:shrink-0 flex flex-col gap-1">
                    {SUB_NAV.map(item => (
                        <Link
                            key={item.to}
                            to={item.to}
                            className="px-3 py-[7px] rounded-lg text-sm font-medium transition-colors"
                            activeProps={{ className: 'bg-brand-primary-soft text-brand-primary' }}
                            inactiveProps={{
                                className: 'text-fg-2 hover:bg-surface-2 hover:text-fg-1',
                            }}
                        >
                            {i18n._(item.label)}
                        </Link>
                    ))}
                </nav>
                <div className="flex-1 min-w-0 flex flex-col gap-[18px]">
                    <Outlet />
                </div>
            </div>
        );
    },
    staticData: { title: msg`Settings` },
});
