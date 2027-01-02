using System.Text.RegularExpressions;
using FluentValidation;

namespace Balance.Web.Validation;

internal static partial class RuleBuilderExtensions
{
    // Currency codes are stored in their canonical ISO 4217 form (uppercase ASCII, optional
    // digit suffix), which keeps user-supplied codes aligned with the seeded Currencies rows and
    // the foreign keys that reference them.
    public static IRuleBuilderOptions<T, string> IsCurrencyCode<T>(
        this IRuleBuilder<T, string> rule
    ) =>
        rule.NotEmpty()
            .Length(2, 8)
            .Matches(CurrencyCodeRegex())
            .WithMessage("'{PropertyName}' must be 2-8 uppercase ASCII letters or digits.");

    public static IRuleBuilderOptions<T, string?> IsIban<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Matches(IbanRegex()).WithMessage("Iban must be a valid IBAN.");

    // Shape only, deliberately no allowlist: the SPA's icon registry decides which icons exist,
    // and an unknown stored name renders the AccountType's default icon.
    public static IRuleBuilderOptions<T, string?> IsIconName<T>(
        this IRuleBuilder<T, string?> rule
    ) =>
        rule.MaximumLength(64)
            .Matches(IconNameRegex())
            .WithMessage("IconName must be a kebab-case icon identifier (e.g. 'piggy-bank').");

    [GeneratedRegex("^[A-Z][A-Z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyCodeRegex();

    [GeneratedRegex(@"^[A-Z]{2}[0-9]{2}[A-Z0-9]{1,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex IbanRegex();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex IconNameRegex();
}
