import { msg } from '@lingui/core/macro';
import { createFileRoute, Outlet } from '@tanstack/react-router';

export const Route = createFileRoute('/_app/settings/bank-accounts')({
    component: () => <Outlet />,
    staticData: { title: msg`Bank accounts` },
});
