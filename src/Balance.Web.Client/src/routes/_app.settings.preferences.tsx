import { msg } from '@lingui/core/macro';
import { createFileRoute } from '@tanstack/react-router';
import { Preferences } from '../screens/Preferences';

export const Route = createFileRoute('/_app/settings/preferences')({
    component: Preferences,
    staticData: { title: msg`Preferences` },
});
