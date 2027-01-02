import { useState } from 'react';
import { Form } from 'react-aria-components';
import { Trans, useLingui } from '@lingui/react/macro';
import { useCreateAccount, useUpdateAccount, type Account } from '../api/accounts';
import { useCurrencies } from '../api/currencies';
import { AccountIconPicker } from '../components/AccountIconPicker';
import { AccountSelect } from '../components/AccountSelect';
import { FieldError } from '../components/FieldError';
import { FormErrorBanner } from '../components/FormErrorBanner';
import { Button } from '../components/ui/Button';
import { Checkbox } from '../components/ui/Checkbox';
import { Modal, ModalFooter } from '../components/ui/Modal';
import { Select, SelectItem } from '../components/ui/Select';
import { TextField } from '../components/ui/TextField';
import { useToast } from '../components/ui/Toast';
import { ACCOUNT_TYPE_LABELS } from '../i18n/labels';
import { ACCOUNT_TYPE_ORDER, type AccountType, type Horizon, HORIZON_ORDER } from '../lib/domain';
import { handleFormError } from '../lib/formErrors';

type Props = { onClose: () => void } & ({ mode: 'create' } | { mode: 'edit'; account: Account });

export function AccountFormModal(props: Props) {
    const { t, i18n } = useLingui();
    const HORIZON_LABELS: Record<Horizon, string> = {
        ShortTerm: t`Short-term spending`,
        MediumTerm: t`Medium-term reserves`,
        LongTerm: t`Long-term holdings`,
    };
    const create = useCreateAccount();
    const update = useUpdateAccount();
    const toast = useToast();
    const currencies = useCurrencies();

    const initial =
        props.mode === 'edit'
            ? {
                  name: props.account.name,
                  code: props.account.code,
                  accountType: props.account.type,
                  currencyCode: props.account.currencyCode,
                  isPostable: props.account.isPostable,
                  isLiquid: props.account.isLiquid,
                  horizon: props.account.horizon,
                  parentId: props.account.parentId,
                  icon: props.account.icon,
              }
            : {
                  name: '',
                  code: '',
                  accountType: 'Asset' as AccountType,
                  currencyCode: '',
                  isPostable: true,
                  isLiquid: true,
                  horizon: 'ShortTerm' as Horizon,
                  parentId: null as Account['parentId'],
                  icon: null as Account['icon'],
              };

    const [name, setName] = useState(initial.name);
    const [code, setCode] = useState(initial.code);
    const [accountType, setAccountType] = useState<AccountType>(initial.accountType);
    const [currencyCode, setCurrencyCode] = useState(initial.currencyCode);
    const [isPostable, setIsPostable] = useState(initial.isPostable);
    const [isLiquid, setIsLiquid] = useState(initial.isLiquid);
    const [horizon, setHorizon] = useState<Horizon>(initial.horizon);
    const [parentId, setParentId] = useState<Account['parentId']>(initial.parentId);
    const [icon, setIcon] = useState<Account['icon']>(initial.icon);
    const [topError, setTopError] = useState<string | null>(null);
    const [fieldErrors, setFieldErrors] = useState<Record<string, string[]> | null>(null);

    const isPending = create.isPending || update.isPending;
    const currencyList = Array.from(currencies.data?.values() ?? []);

    async function submit() {
        setTopError(null);
        setFieldErrors(null);
        try {
            if (props.mode === 'create') {
                await create.mutateAsync({
                    name,
                    code,
                    accountType,
                    currencyCode,
                    isPostable,
                    isLiquid,
                    horizon,
                    parentAccountId: parentId,
                    iconName: icon,
                });
            } else {
                await update.mutateAsync({
                    id: props.account.id,
                    original: {
                        name: props.account.name,
                        code: props.account.code,
                        accountType: props.account.type,
                        currencyCode: props.account.currencyCode,
                        isPostable: props.account.isPostable,
                        isLiquid: props.account.isLiquid,
                        horizon: props.account.horizon,
                        parentAccountId: props.account.parentId,
                        iconName: props.account.icon,
                    },
                    edited: {
                        name,
                        code,
                        accountType,
                        currencyCode,
                        isPostable,
                        isLiquid,
                        horizon,
                        parentAccountId: parentId,
                        iconName: icon,
                    },
                });
            }
            props.onClose();
        } catch (err) {
            handleFormError(err, { setFieldErrors, setTopError, toast: toast.error });
        }
    }

    return (
        <Modal
            open
            onClose={props.onClose}
            title={props.mode === 'create' ? t`New account` : t`Edit account`}
            width="sm"
        >
            <Form
                validationErrors={fieldErrors ?? undefined}
                onSubmit={e => {
                    e.preventDefault();
                    void submit();
                }}
            >
                <FormErrorBanner message={topError} />

                <div className="flex flex-col gap-1 mb-3">
                    <span className="text-xs font-medium text-fg-2">
                        <Trans>Icon</Trans>
                    </span>
                    <AccountIconPicker accountType={accountType} value={icon} onChange={setIcon} />
                    <FieldError name="IconName" errors={fieldErrors} />
                </div>

                <TextField
                    label={t`Name`}
                    name="Name"
                    value={name}
                    onChange={setName}
                    isRequired
                    maxLength={200}
                    autoFocus
                    className="mb-3"
                />

                <TextField
                    label={t`Code`}
                    name="Code"
                    value={code}
                    onChange={setCode}
                    isRequired
                    maxLength={32}
                    placeholder={t`e.g. 5110`}
                    inputClassName="tabular-nums"
                    className="mb-3"
                />

                <Select
                    label={t`Type`}
                    name="AccountType"
                    value={accountType}
                    onChange={key => {
                        setAccountType(key as AccountType);
                        setParentId(null);
                    }}
                    className="mb-3"
                >
                    {ACCOUNT_TYPE_ORDER.map(type => (
                        <SelectItem key={type} id={type}>
                            {i18n._(ACCOUNT_TYPE_LABELS[type])}
                        </SelectItem>
                    ))}
                </Select>

                <Select
                    label={t`Currency`}
                    name="CurrencyCode"
                    value={currencyCode === '' ? null : currencyCode}
                    onChange={key => {
                        setCurrencyCode(key === null ? '' : String(key));
                        setParentId(null);
                    }}
                    isRequired
                    placeholder={t`Select…`}
                    className="mb-3"
                >
                    {currencyList.map(c => (
                        <SelectItem key={c.code} id={c.code}>
                            {c.code} - {c.name}
                        </SelectItem>
                    ))}
                </Select>

                <div className="flex flex-col gap-1 mb-3">
                    <span className="text-xs font-medium text-fg-2">
                        <Trans>Parent account</Trans>
                    </span>
                    {/* Eligible parents: non-postable placeholders sharing the chosen type and
                     *  currency. In edit mode the account's own subtree is excluded so it can't
                     *  become its own ancestor; deeper cycles are rejected server-side too. */}
                    <AccountSelect
                        value={parentId}
                        onChange={id => {
                            setParentId(id);
                        }}
                        onClear={() => {
                            setParentId(null);
                        }}
                        placeholdersOnly
                        type={accountType}
                        currencyCode={currencyCode || undefined}
                        excludeSubtreeOf={props.mode === 'edit' ? props.account.id : undefined}
                        disabled={currencyCode === ''}
                        noneLabel={t`None (top level)`}
                        placeholder={t`None (top level)`}
                        ariaLabel={t`Parent account`}
                    />
                    <span className="text-xs text-fg-3">
                        <Trans>
                            Only non-postable accounts of the same type and currency can be parents.
                        </Trans>
                    </span>
                    <FieldError name="ParentAccountId" errors={fieldErrors} />
                </div>

                <Checkbox isSelected={isPostable} onChange={setIsPostable}>
                    <span className="flex flex-col">
                        <span className="text-xs font-medium text-fg-2">
                            <Trans>Can contain transactions</Trans>
                        </span>
                        <span className="text-xs text-fg-3">
                            <Trans>
                                Uncheck to make this a roll-up account that only totals its
                                children.
                            </Trans>
                        </span>
                    </span>
                </Checkbox>

                {/* Liquidity and Horizon only mean something on the balance sheet —
                 *  Income/Expense/Equity accounts carry the defaults and the server ignores them. */}
                {(accountType === 'Asset' || accountType === 'Liability') && (
                    <>
                        <div className="mt-3">
                            <Checkbox isSelected={isLiquid} onChange={setIsLiquid}>
                                <span className="flex flex-col">
                                    <span className="text-xs font-medium text-fg-2">
                                        <Trans>Liquid: counts toward liquid net worth</Trans>
                                    </span>
                                    <span className="text-xs text-fg-3">
                                        <Trans>
                                            Uncheck for long-term holdings such as a house,
                                            mortgage, or investment portfolio.
                                        </Trans>
                                    </span>
                                </span>
                            </Checkbox>
                        </div>

                        {/* Horizon groups balance trends by magnitude on the dashboard (ADR-0030):
                         *  Short-term spending, Medium-term reserves, Long-term holdings. */}
                        <Select
                            label={t`Horizon`}
                            name="Horizon"
                            value={horizon}
                            onChange={key => {
                                setHorizon(key as Horizon);
                            }}
                            description={t`Groups this account into a dashboard balance chart by how soon you'll draw on it.`}
                            className="mt-3"
                        >
                            {HORIZON_ORDER.map(h => (
                                <SelectItem key={h} id={h}>
                                    {HORIZON_LABELS[h]}
                                </SelectItem>
                            ))}
                        </Select>
                    </>
                )}

                <ModalFooter>
                    <Button variant="ghost" onPress={props.onClose} isDisabled={isPending}>
                        <Trans>Cancel</Trans>
                    </Button>
                    <Button type="submit" variant="primary" isDisabled={isPending}>
                        {isPending ? (
                            <Trans>Saving…</Trans>
                        ) : props.mode === 'create' ? (
                            <Trans>Create</Trans>
                        ) : (
                            <Trans>Save</Trans>
                        )}
                    </Button>
                </ModalFooter>
            </Form>
        </Modal>
    );
}
