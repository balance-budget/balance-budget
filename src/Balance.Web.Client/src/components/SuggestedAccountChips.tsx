import { useLingui } from '@lingui/react/macro';
import { useAccountIndex } from '../api/accounts';
import { accountPathText } from '../lib/accountTree';
import type { AccountId } from '../lib/domain';
import { AccountLabel } from './AccountLabel';
import { ChoiceChip, OtherAccountChip } from './ChoiceChip';
import { Icon } from './Icon';

/** A Suggestion's candidate Accounts (ADR-0043), offered as one-click picks when the row was
 *  not confident enough to be filled in. */
export function SuggestedAccountChips({
    accountIds,
    disabled = false,
    onPick,
    onOther,
}: {
    accountIds: AccountId[];
    disabled?: boolean;
    onPick: (accountId: AccountId) => void;
    /** Adds the way out to picking another Account by hand. */
    onOther?: () => void;
}) {
    const { t } = useLingui();
    const byId = useAccountIndex();
    return (
        <div className="flex flex-wrap items-center gap-1" aria-label={t`Suggested accounts`}>
            {accountIds.map(accountId => (
                <ChoiceChip
                    key={accountId}
                    onPress={() => {
                        onPick(accountId);
                    }}
                    isDisabled={disabled}
                    aria-label={t`Use ${accountPathText(byId, accountId, '')}`}
                >
                    <Icon name="sparkles" size={11} strokeWidth={2} className="shrink-0" />
                    <AccountLabel accountId={accountId} glyph="none" />
                </ChoiceChip>
            ))}
            {onOther && <OtherAccountChip onPress={onOther} isDisabled={disabled} />}
        </div>
    );
}
