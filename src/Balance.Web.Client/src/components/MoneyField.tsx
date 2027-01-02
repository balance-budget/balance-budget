import { useCurrencyCatalog } from '../api/currencies';
import { cx } from '../lib/cx';
import { scaleOf } from '../lib/money';
import { NumberField, type NumberFieldProps } from './ui/NumberField';

type MoneyFieldProps = Omit<
    NumberFieldProps,
    'value' | 'defaultValue' | 'onChange' | 'formatOptions'
> & {
    /** The amount as the user entered it, in major units; '' when empty. */
    value: string;
    onChange: (value: string) => void;
    /** Formats and caps the decimals to this currency; null until one is known. */
    currencyCode: string | null;
};

// Intl's currency style only takes a well-formed ISO 4217 code; catalog codes
// may be longer (e.g. a custom token), and those fall back to plain decimals.
const ISO_CURRENCY_CODE = /^[A-Z]{3}$/;

/**
 * The amount input every form uses. The draft stays a major-unit string, which
 * `parseMoney` turns into exact minor units against the account's currency at
 * submit (ADR-0002); this field only formats it and refuses more decimals than the
 * currency has.
 */
export function MoneyField({
    value,
    onChange,
    currencyCode,
    inputClassName,
    ...props
}: MoneyFieldProps) {
    const catalog = useCurrencyCatalog();
    const scale = scaleOf(currencyCode ?? '', catalog);
    const digits = { minimumFractionDigits: scale, maximumFractionDigits: scale };
    const formatOptions: Intl.NumberFormatOptions =
        currencyCode !== null && ISO_CURRENCY_CODE.test(currencyCode)
            ? {
                  style: 'currency',
                  currency: currencyCode,
                  currencyDisplay: 'narrowSymbol',
                  ...digits,
              }
            : digits;

    return (
        <NumberField
            {...props}
            value={value === '' ? Number.NaN : Number(value)}
            onChange={n => {
                onChange(Number.isNaN(n) ? '' : String(n));
            }}
            formatOptions={formatOptions}
            inputClassName={cx('text-right font-mono', inputClassName)}
        />
    );
}
