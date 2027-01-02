using Balance.Integration.Importing;
using CsvHelper;

namespace Balance.Integration.Ing.Models.BankAccount;

internal enum DebitCredit
{
    [CsvEnumName("Debit", "Af")]
    Debit,

    [CsvEnumName("Credit", "Bij")]
    Credit,
}

internal static class DebitCreditExtensions
{
    /// <summary>The amount in minor units, negative for money out (ADR-0002).</summary>
    public static long ToSignedMinorUnits(this DebitCredit debitCredit, decimal amount)
    {
        var minorUnits = StatementValues.ToMinorUnits(amount);
        return debitCredit is DebitCredit.Debit ? -minorUnits : minorUnits;
    }
}
