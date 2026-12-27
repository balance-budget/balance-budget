using Balance.Data;
using Balance.Services.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.BankTransactions;

/// <summary>
/// Resolves the Counter-side BankAccount (ADR 0042) of a batch of rows in one query: the
/// BankAccounts carrying any of their stored, canonical <c>CounterpartyAccountNumber</c>s in any
/// identifier column. Batched rather than correlated per row because matching three columns
/// needs an APPLY, which SQLite cannot translate.
/// </summary>
internal sealed class CounterSideBankAccounts
{
    private readonly Dictionary<string, CounterSideBankAccountOutput> _byIdentifier;

    private CounterSideBankAccounts(Dictionary<string, CounterSideBankAccountOutput> byIdentifier)
    {
        _byIdentifier = byIdentifier;
    }

    public static async Task<CounterSideBankAccounts> LoadAsync(
        BalanceDbContext dbContext,
        IEnumerable<string?> counterpartyAccountNumbers,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        var values = counterpartyAccountNumbers
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var byIdentifier = new Dictionary<string, CounterSideBankAccountOutput>(
            StringComparer.Ordinal
        );
        if (values.Count == 0)
            return new CounterSideBankAccounts(byIdentifier);

        var bankAccounts = await dbContext
            .BankAccounts.AsNoTracking()
            .Where(b =>
                values.Contains(b.Iban!)
                || values.Contains(b.AccountNumber!)
                || values.Contains(b.CardIdentifier!)
            )
            .Select(b => new
            {
                Output = new CounterSideBankAccountOutput(b.Id, b.AccountId, b.CounterpartyId),
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
            })
            .ToListAsync(cancellationToken);

        foreach (var bankAccount in bankAccounts)
        {
            foreach (
                var identifier in new[]
                {
                    bankAccount.Iban,
                    bankAccount.AccountNumber,
                    bankAccount.CardIdentifier,
                }
            )
            {
                if (identifier is not null)
                    byIdentifier.TryAdd(identifier, bankAccount.Output);
            }
        }
        return new CounterSideBankAccounts(byIdentifier);
    }

    public CounterSideBankAccountOutput? For(string? counterpartyAccountNumber) =>
        counterpartyAccountNumber is not null
        && _byIdentifier.TryGetValue(counterpartyAccountNumber, out var output)
            ? output
            : null;
}
