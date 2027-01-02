using Balance.Data.Entities.Ids;

namespace Balance.Data.Entities;

/// <summary>
/// A value object pairing an integer amount of minor units (cents, satoshi, etc.) with a Currency.
/// Same-currency arithmetic is type-checked; cross-currency arithmetic throws
/// <see cref="InvalidOperationException"/> (a programmer error, not a domain error).
/// </summary>
public readonly record struct Money(long Amount, CurrencyCode CurrencyCode)
{
    public static Money Zero(CurrencyCode currencyCode) => new(0L, currencyCode);

    public bool IsZero => Amount == 0L;

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(checked(left.Amount + right.Amount), left.CurrencyCode);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(checked(left.Amount - right.Amount), left.CurrencyCode);
    }

    public static Money operator -(Money money) => new(checked(-money.Amount), money.CurrencyCode);

    public static Money operator *(Money money, long factor) =>
        new(checked(money.Amount * factor), money.CurrencyCode);

    public static Money operator *(long factor, Money money) => money * factor;

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (left.CurrencyCode != right.CurrencyCode)
        {
            throw new InvalidOperationException(
                $"Cannot operate on Money values of different currencies: "
                    + $"{left.CurrencyCode.Value} and {right.CurrencyCode.Value}."
            );
        }
    }
}
