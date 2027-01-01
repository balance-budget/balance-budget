import { Button as AriaButton } from 'react-aria-components';
import { useLingui } from '@lingui/react/macro';
import { useAccountIndex } from '../api/accounts';
import { accountPathText } from '../lib/accountTree';
import { cx } from '../lib/cx';
import type { AccountId } from '../lib/domain';
import { AccountLabel } from './AccountLabel';

/** A Suggestion's candidate Accounts (ADR-0043), offered as one-click picks when the row was
 *  not confident enough to be filled in. */
export function SuggestedAccountChips({
    accountIds,
    disabled = false,
    onPick,
}: {
    accountIds: AccountId[];
    disabled?: boolean;
    onPick: (accountId: AccountId) => void;
}) {
    const { t } = useLingui();
    const byId = useAccountIndex();
    return (
        <div className="flex flex-wrap items-center gap-1" aria-label={t`Suggested accounts`}>
            {accountIds.map(accountId => (
                <AriaButton
                    key={accountId}
                    onPress={() => {
                        onPick(accountId);
                    }}
                    isDisabled={disabled}
                    aria-label={t`Use ${accountPathText(byId, accountId, '')}`}
                    className={cx(
                        'max-w-full px-1.5 py-0.5 rounded-md text-xs text-fg-2 border border-border-soft cursor-pointer outline-none',
                        'data-[focus-visible]:ring-1 data-[focus-visible]:ring-brand-primary data-[hovered]:text-fg-1 data-[hovered]:bg-surface-2',
                        'disabled:opacity-60 disabled:cursor-default',
                    )}
                >
                    <AccountLabel accountId={accountId} glyph="none" />
                </AriaButton>
            ))}
        </div>
    );
}
