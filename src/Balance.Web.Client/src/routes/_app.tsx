import { useEffect, useState } from 'react';
import { Trans, useLingui } from '@lingui/react/macro';
import { createFileRoute, redirect, useRouterState } from '@tanstack/react-router';
import { currentUserQuery } from '../api/auth';
import { AppShell } from '../components/AppShell';
import { Launcher } from '../components/Launcher';
import { PageHeaderProvider } from '../components/PageHeader';
import { Sidebar } from '../components/Sidebar';

/** Every signed-in page. Signed-out visitors are sent to the login page first. */
export const Route = createFileRoute('/_app')({
    beforeLoad: async ({ context, location }) => {
        // Cached data is trusted here; useCurrentUser keeps it fresh in the background.
        const user = await context.queryClient.query({ ...currentUserQuery, staleTime: 'static' });
        if (user === null) {
            throw redirect({
                to: '/login',
                search: { returnTo: location.pathname },
                replace: true,
            });
        }
    },
    pendingComponent: () => (
        <div className="min-h-dvh flex items-center justify-center text-sm text-fg-3">
            <Trans>Loading…</Trans>
        </div>
    ),
    component: function AppLayout() {
        const pathname = useRouterState({ select: s => s.location.pathname });
        const { i18n } = useLingui();
        const titleDescriptor = useRouterState({ select: s => s.matches.at(-1)?.staticData.title });
        const title = titleDescriptor ? i18n._(titleDescriptor) : 'Balance';

        // The drawer belongs to the page it was opened on, so navigating closes it.
        const [drawerPath, setDrawerPath] = useState<string | null>(null);
        const drawerOpen = drawerPath === pathname;
        const [launcherOpen, setLauncherOpen] = useState(false);

        // Cmd-K / Ctrl-K opens the launcher from anywhere in the app.
        useEffect(() => {
            function onKeyDown(e: KeyboardEvent) {
                if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
                    e.preventDefault();
                    setLauncherOpen(true);
                }
            }
            window.addEventListener('keydown', onKeyDown);
            return () => {
                window.removeEventListener('keydown', onKeyDown);
            };
        }, []);

        return (
            <PageHeaderProvider>
                <div className="flex min-h-screen">
                    <Sidebar
                        open={drawerOpen}
                        onClose={() => {
                            setDrawerPath(null);
                        }}
                    />
                    <AppShell
                        fallbackTitle={title}
                        onMenuClick={() => {
                            setDrawerPath(pathname);
                        }}
                        onSearchClick={() => {
                            setLauncherOpen(true);
                        }}
                    />
                    <Launcher
                        open={launcherOpen}
                        onClose={() => {
                            setLauncherOpen(false);
                        }}
                    />
                </div>
            </PageHeaderProvider>
        );
    },
});
