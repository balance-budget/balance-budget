using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;

namespace Balance.Integration.Importing;

/// <summary>The refusals every bank's extractor shares, with the same codes and wording.</summary>
public static class StatementGuards
{
    /// <summary>
    /// Refuses a BankAccount a statement cannot be imported onto: it must be one of your own and
    /// use the statement's currency. <paramref name="statementName"/> names the statement in the
    /// message, e.g. <c>"ING current-account"</c>.
    /// </summary>
    public static InvariantError? RefuseAccount(
        BankAccount bankAccount,
        CurrencyCode statementCurrency,
        string statementName
    )
    {
        ArgumentNullException.ThrowIfNull(bankAccount);

        if (bankAccount.AccountId is null)
        {
            return new InvariantError(
                ErrorCodes.ImportBankAccountNotOwned,
                "BankTransactions can only be imported onto one of your own BankAccounts "
                    + "(BankAccount.AccountId must be set)."
            );
        }

        if (bankAccount.CurrencyCode != statementCurrency)
        {
            return new InvariantError(
                ErrorCodes.ImportCurrencyMismatch,
                $"{statementName} statements are in {statementCurrency.Value}; this BankAccount "
                    + $"uses {bankAccount.CurrencyCode?.Value ?? "(none)"}."
            );
        }

        return null;
    }

    public static InvariantError FormatInvalid(string statementName, string detail) =>
        new(ErrorCodes.ImportFormatInvalid, $"Failed to read {statementName} statement: {detail}");
}
