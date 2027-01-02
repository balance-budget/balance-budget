import { msg } from '@lingui/core/macro';
import { createFileRoute, Outlet } from '@tanstack/react-router';

export const Route = createFileRoute('/_app/loans')({
    component: () => <Outlet />,
    staticData: { title: msg`Loans` },
});
