/*
 * Display labels for domain enum values. Each map holds Lingui message
 * descriptors, so a component renders one through `i18n._(LABELS[value])` and the
 * label follows the active language. Keep every enum label here rather than in the
 * screen that happens to show it.
 */

import type { MessageDescriptor } from '@lingui/core';
import { msg } from '@lingui/core/macro';
import type { BankAccountOwnerFilter } from '../api/bankAccounts';
import type { BankTransactionFilter } from '../api/bankTransactions';
import type { NetWorthRange, TrendRange } from '../api/dashboard';
import type { RepaymentType } from '../api/loans';
import type { Cadence } from '../api/outlook';
import type { AccountType, BankAccountType, Horizon, ReconciliationStatus } from '../lib/domain';
import type { ThemePreference } from '../lib/theme';
import type { DateFormatPref, NumberFormatPref } from './region';

export const ACCOUNT_TYPE_LABELS: Record<AccountType, MessageDescriptor> = {
    Asset: msg`Asset`,
    Liability: msg`Liability`,
    Equity: msg`Equity`,
    Income: msg`Income`,
    Expense: msg`Expense`,
};

/** Section and group headings over a list of accounts of one type. */
export const ACCOUNT_TYPE_PLURAL_LABELS: Record<AccountType, MessageDescriptor> = {
    Asset: msg`Assets`,
    Liability: msg`Liabilities`,
    Equity: msg`Equity`,
    Income: msg`Income`,
    Expense: msg`Expenses`,
};

export const HORIZON_LABELS: Record<Horizon, MessageDescriptor> = {
    ShortTerm: msg`Short-term spending`,
    MediumTerm: msg`Medium-term reserves`,
    LongTerm: msg`Long-term holdings`,
};

export const RECONCILIATION_STATUS_LABELS: Record<ReconciliationStatus, MessageDescriptor> = {
    Uncleared: msg`Uncleared`,
    Cleared: msg`Cleared`,
    Reconciled: msg`Reconciled`,
};

export const BANK_ACCOUNT_TYPE_LABELS: Record<BankAccountType, MessageDescriptor> = {
    Current: msg`Current account`,
    Savings: msg`Savings account`,
    Card: msg`Credit card`,
};

export const BANK_ACCOUNT_OWNER_FILTER_LABELS: Record<BankAccountOwnerFilter, MessageDescriptor> = {
    Mine: msg`Mine`,
    Others: msg`Others`,
};

export const BANK_TRANSACTION_FILTER_LABELS: Record<BankTransactionFilter, MessageDescriptor> = {
    Inbox: msg`Inbox`,
    Matched: msg`Matched`,
    Dismissed: msg`Dismissed`,
    All: msg`All`,
};

export const CADENCE_LABELS: Record<Cadence, MessageDescriptor> = {
    Once: msg`Once`,
    Weekly: msg`Weekly`,
    Monthly: msg`Monthly`,
    Quarterly: msg`Quarterly`,
    Yearly: msg`Yearly`,
};

export const REPAYMENT_TYPE_LABELS: Record<RepaymentType, MessageDescriptor> = {
    Annuity: msg`Annuity`,
    Linear: msg`Linear`,
    InterestOnly: msg`Interest-only`,
};

/** Compact chart range pills: one month, three months, one year, … */
export const TREND_RANGE_LABELS: Record<TrendRange, MessageDescriptor> = {
    '1M': msg`1M`,
    '3M': msg`3M`,
    '6M': msg`6M`,
    '1Y': msg`1Y`,
};

export const NET_WORTH_RANGE_LABELS: Record<NetWorthRange, MessageDescriptor> = {
    '1Y': msg`1Y`,
    '3Y': msg`3Y`,
    All: msg`All`,
};

export const THEME_PREFERENCE_LABELS: Record<ThemePreference, MessageDescriptor> = {
    auto: msg`Auto (match system)`,
    light: msg`Light`,
    dark: msg`Dark`,
};

export const DATE_FORMAT_LABELS: Record<DateFormatPref, MessageDescriptor> = {
    locale: msg`Match language`,
    iso: msg`ISO 8601`,
};

export const NUMBER_FORMAT_LABELS: Record<NumberFormatPref, MessageDescriptor> = {
    locale: msg`Match language`,
    iso: msg`ISO`,
};
