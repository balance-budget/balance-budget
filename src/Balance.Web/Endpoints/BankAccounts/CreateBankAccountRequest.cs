using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Web.Validation;
using FluentValidation;

namespace Balance.Web.Endpoints.BankAccounts;

internal sealed record CreateBankAccountRequest(
    BankAccountType Type,
    string? Iban,
    string? AccountNumber,
    string? CardIdentifier,
    BankAccountId? FundingBankAccountId,
    string? Bic,
    string? BankName,
    string? AccountHolderName,
    CurrencyCode? CurrencyCode,
    string? ImporterKey,
    AccountId? AccountId,
    CounterpartyId? CounterpartyId
);

internal sealed class CreateBankAccountRequestValidator
    : AbstractValidator<CreateBankAccountRequest>
{
    public CreateBankAccountRequestValidator()
    {
        RuleFor(x => x.Iban).IsIban().When(x => !string.IsNullOrWhiteSpace(x.Iban));
        RuleFor(x => x.AccountNumber).MaximumLength(64);
        RuleFor(x => x.CardIdentifier).MaximumLength(64);
        RuleFor(x => x.Bic).MaximumLength(11);
        RuleFor(x => x.BankName).MaximumLength(128);
        RuleFor(x => x.AccountHolderName).MaximumLength(128);
        RuleFor(x => x.CurrencyCode!.Value.Value)
            .IsCurrencyCode()
            .When(x => x.CurrencyCode is not null);
        RuleFor(x => x.ImporterKey).MaximumLength(64);
    }
}

internal sealed class UpdateBankAccountInputValidator : AbstractValidator<UpdateBankAccountInput>
{
    public UpdateBankAccountInputValidator()
    {
        RuleFor(x => x.Iban).IsIban().When(x => !string.IsNullOrWhiteSpace(x.Iban));
        RuleFor(x => x.AccountNumber).MaximumLength(64);
        RuleFor(x => x.CardIdentifier).MaximumLength(64);
        RuleFor(x => x.Bic).MaximumLength(11);
        RuleFor(x => x.BankName).MaximumLength(128);
        RuleFor(x => x.AccountHolderName).MaximumLength(128);
        RuleFor(x => x.CurrencyCode!.Value.Value)
            .IsCurrencyCode()
            .When(x => x.CurrencyCode is not null);
        RuleFor(x => x.ImporterKey).MaximumLength(64);
    }
}
