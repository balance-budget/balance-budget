/*
 * Display labels for domain enum values. Each map holds Lingui message
 * descriptors, so a component renders one through `i18n._(LABELS[value])` and the
 * label follows the active language. Keep every enum label here rather than in the
 * screen that happens to show it.
 */

import type { MessageDescriptor } from '@lingui/core';
import { msg } from '@lingui/core/macro';
import type { NetWorthRange, TrendRange } from '../api/dashboard';
import type { AccountType, BankAccountType } from '../lib/domain';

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

export const BANK_ACCOUNT_TYPE_LABELS: Record<BankAccountType, MessageDescriptor> = {
    Current: msg`Current account`,
    Savings: msg`Savings account`,
    Card: msg`Credit card`,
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
