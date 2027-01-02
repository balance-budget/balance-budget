import { msg } from '@lingui/core/macro';
import { createFileRoute, Outlet } from '@tanstack/react-router';

export const Route = createFileRoute('/_app/counterparties')({
    component: () => <Outlet />,
    staticData: { title: msg`Counterparties` },
});
