import { msg } from '@lingui/core/macro';
import { createFileRoute } from '@tanstack/react-router';
import { Loans } from '../screens/Loans';

export const Route = createFileRoute('/_app/loans/')({
    component: Loans,
    staticData: { title: msg`Loans` },
});
