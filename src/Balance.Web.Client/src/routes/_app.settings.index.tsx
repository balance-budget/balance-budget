import { createFileRoute, redirect } from '@tanstack/react-router';

export const Route = createFileRoute('/_app/settings/')({
    beforeLoad: () => {
        throw redirect({
            to: '/settings/bank-accounts',
            search: { owner: 'Mine', page: 1, q: '' },
        });
    },
});
