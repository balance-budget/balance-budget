import { msg } from '@lingui/core/macro';
import { createFileRoute } from '@tanstack/react-router';
import { JournalDetail } from '../screens/JournalDetail';
import { asJournalEntryId } from '../lib/domain';

export const Route = createFileRoute('/_app/journal/$id')({
    component: function JournalDetailRoute() {
        const { id } = Route.useParams();
        return <JournalDetail id={asJournalEntryId(id)} />;
    },
    staticData: { title: msg`Journal entry` },
});
