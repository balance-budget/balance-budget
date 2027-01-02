import { createFileRoute, Outlet } from '@tanstack/react-router';

/** The signed-out pages (login, first-run setup): a single centered card. */
export const Route = createFileRoute('/_auth')({
    component: () => (
        <div className="min-h-dvh flex items-center justify-center px-4">
            <Outlet />
        </div>
    ),
});
