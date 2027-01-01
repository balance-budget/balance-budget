using System.Security.Cryptography;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Tests.Api.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace Balance.Tests.Services;

internal sealed class SuggestionServiceTests : EndpointsTestsBase
{
    private static readonly CurrencyCode Eur = new("EUR");

    [Test]
    public async Task Inbox_row_is_suggested_the_account_of_similar_confirmed_rows(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);
        var groceries = await fixture.CreateAccountAsync("Groceries", cancellationToken);
        var fuel = await fixture.CreateAccountAsync("Fuel", cancellationToken);
        var albertHeijn = await fixture.CreateCounterpartyAsync("Albert Heijn", cancellationToken);
        for (var i = 0; i < 3; i++)
        {
            await fixture.CategorizeAsync(
                $"ALBERT HEIJN {1000 + i}",
                albertHeijn,
                groceries,
                cancellationToken
            );
        }

        await fixture.CategorizeAsync("SHELL STATION 12", null, fuel, cancellationToken);

        var row = await fixture.CreateRowAsync("ALBERT HEIJN 9999", null, cancellationToken);
        var suggestion = await fixture.InboxSuggestionAsync(row, cancellationToken);

        await Assert.That(suggestion).IsNotNull();
        await Assert.That(suggestion!.Accounts[0].AccountId).IsEqualTo(groceries);
        await Assert.That(suggestion.Support).IsEqualTo(3);
        await Assert.That(suggestion.IsSelfTransfer).IsFalse();
        // Too little history to calibrate, so nothing is pre-filled yet.
        await Assert.That(suggestion.Prefill).IsFalse();
        // No confident Counterparty yet: the statement name matches the existing one by name.
        await Assert.That(suggestion.CounterpartyId).IsEqualTo(albertHeijn);
        await Assert.That(suggestion.NewCounterpartyName).IsNull();
    }

    [Test]
    public async Task Unknown_statement_name_becomes_the_new_counterparty_default(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);

        var row = await fixture.CreateRowAsync("JUMBO 4411 ZWOLLE", null, cancellationToken);
        var suggestion = await fixture.InboxSuggestionAsync(row, cancellationToken);

        await Assert.That(suggestion).IsNotNull();
        await Assert.That(suggestion!.Accounts).IsEmpty();
        await Assert.That(suggestion.CounterpartyId).IsNull();
        await Assert.That(suggestion.NewCounterpartyName).IsEqualTo("Jumbo Zwolle");
    }

    [Test]
    public async Task Transfer_to_an_own_bank_account_is_suggested_as_a_prefilled_self_transfer(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);
        var savings = await fixture.CreateAccountAsync(
            "Savings",
            cancellationToken,
            AccountType.Asset
        );
        var savingsIban = await fixture.LinkOwnBankAccountAsync(savings, cancellationToken);

        var row = await fixture.CreateRowAsync(
            "Naar spaarrekening",
            savingsIban,
            cancellationToken
        );
        var suggestion = await fixture.InboxSuggestionAsync(row, cancellationToken);

        await Assert.That(suggestion).IsNotNull();
        await Assert.That(suggestion!.IsSelfTransfer).IsTrue();
        await Assert.That(suggestion.Prefill).IsTrue();
        await Assert.That(suggestion.Accounts.Single().AccountId).IsEqualTo(savings);
        await Assert.That(suggestion.CounterpartyId).IsNull();
    }

    [Test]
    public async Task Accounts_in_another_currency_are_never_suggested(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);
        var groceries = await fixture.CreateAccountAsync("Groceries", cancellationToken);
        await fixture.CategorizeAsync("ALBERT HEIJN 1", null, groceries, cancellationToken);
        await scope
            .ServiceProvider.GetRequiredService<ICurrencyService>()
            .CreateAsync(
                new CreateCurrencyInput(new CurrencyCode("USD"), "US Dollar", 2, "$"),
                cancellationToken
            );
        var dollarFixture = await Fixture.CreateAsync(
            scope.ServiceProvider,
            cancellationToken,
            new CurrencyCode("USD")
        );

        var row = await dollarFixture.CreateRowAsync("ALBERT HEIJN 2", null, cancellationToken);
        var suggestion = await dollarFixture.InboxSuggestionAsync(row, cancellationToken);

        await Assert.That(suggestion?.Accounts ?? []).IsEmpty();
    }

    [Test]
    public async Task A_new_confirmation_is_learned_on_the_next_inbox_read(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);
        var groceries = await fixture.CreateAccountAsync("Groceries", cancellationToken);
        var fuel = await fixture.CreateAccountAsync("Fuel", cancellationToken);
        await fixture.CategorizeAsync("ALBERT HEIJN 1", null, groceries, cancellationToken);
        var row = await fixture.CreateRowAsync("SHELL STATION 7", null, cancellationToken);

        var before = await fixture.InboxSuggestionAsync(row, cancellationToken);
        await fixture.CategorizeAsync("SHELL STATION 3", null, fuel, cancellationToken);
        var after = await fixture.InboxSuggestionAsync(row, cancellationToken);

        await Assert.That(before?.Accounts.Select(a => a.AccountId) ?? []).DoesNotContain(fuel);
        await Assert.That(after!.Accounts[0].AccountId).IsEqualTo(fuel);
    }

    [Test]
    public async Task Detail_carries_the_same_suggestion_as_the_inbox(
        CancellationToken cancellationToken
    )
    {
        using var scope = Factory.Services.CreateScope();
        var fixture = await Fixture.CreateAsync(scope.ServiceProvider, cancellationToken);
        var groceries = await fixture.CreateAccountAsync("Groceries", cancellationToken);
        await fixture.CategorizeAsync("ALBERT HEIJN 1", null, groceries, cancellationToken);
        var row = await fixture.CreateRowAsync("ALBERT HEIJN 2", null, cancellationToken);

        var detail = (await fixture.BankTransactions.GetAsync(row, cancellationToken)).Value!;

        await Assert.That(detail.Suggestion).IsNotNull();
        await Assert.That(detail.Suggestion!.Accounts[0].AccountId).IsEqualTo(groceries);
    }

    private sealed class Fixture
    {
        private readonly IServiceProvider _services;
        private readonly BankAccountId _bankAccountId;
        private readonly CurrencyCode _currency;
        private int _day;

        private Fixture(
            IServiceProvider services,
            BankAccountId bankAccountId,
            CurrencyCode currency
        )
        {
            _services = services;
            _bankAccountId = bankAccountId;
            _currency = currency;
        }

        public IBankTransactionService BankTransactions =>
            _services.GetRequiredService<IBankTransactionService>();

        public static async Task<Fixture> CreateAsync(
            IServiceProvider services,
            CancellationToken cancellationToken,
            CurrencyCode? currency = null
        )
        {
            var code = currency ?? Eur;
            var checking = (
                await services
                    .GetRequiredService<IAccountService>()
                    .CreateAsync(
                        $"Checking-{Guid.NewGuid():N}",
                        AccountType.Asset,
                        code,
                        cancellationToken
                    )
            ).Value!;
            var bankAccount = (
                await services
                    .GetRequiredService<IBankAccountService>()
                    .CreateAsync(OwnBankAccount(checking.Id, code), cancellationToken)
            ).Value!;
            return new Fixture(services, bankAccount.Id, code);
        }

        public async Task<AccountId> CreateAccountAsync(
            string name,
            CancellationToken cancellationToken,
            AccountType type = AccountType.Expense
        ) =>
            (
                await _services
                    .GetRequiredService<IAccountService>()
                    .CreateAsync($"{name}-{Guid.NewGuid():N}", type, _currency, cancellationToken)
            )
                .Value!
                .Id;

        public async Task<CounterpartyId> CreateCounterpartyAsync(
            string name,
            CancellationToken cancellationToken
        ) =>
            (
                await _services
                    .GetRequiredService<ICounterpartyService>()
                    .CreateAsync(name, cancellationToken)
            )
                .Value!
                .Id;

        public async Task<string> LinkOwnBankAccountAsync(
            AccountId accountId,
            CancellationToken cancellationToken
        )
        {
            var input = OwnBankAccount(accountId, _currency);
            await _services
                .GetRequiredService<IBankAccountService>()
                .CreateAsync(input, cancellationToken);
            return input.Iban!;
        }

        public async Task<BankTransactionId> CreateRowAsync(
            string counterpartyName,
            string? counterpartyAccountNumber,
            CancellationToken cancellationToken
        ) =>
            (
                await BankTransactions.CreateAsync(
                    new CreateBankTransactionInput(
                        _bankAccountId,
                        new DateOnly(2026, 1, 1).AddDays(_day++),
                        -1234,
                        _currency,
                        "Betaling",
                        counterpartyName,
                        counterpartyAccountNumber
                    ),
                    cancellationToken
                )
            )
                .Value!
                .Id;

        public async Task CategorizeAsync(
            string counterpartyName,
            CounterpartyId? counterpartyId,
            AccountId accountId,
            CancellationToken cancellationToken
        )
        {
            var row = await CreateRowAsync(counterpartyName, null, cancellationToken);
            var result = await _services
                .GetRequiredService<IBankTransactionCategorizationService>()
                .CategorizeAsync(
                    row,
                    new CategorizeBankTransactionInput(
                        counterpartyId,
                        NewCounterparty: null,
                        Date: new DateOnly(2026, 1, 1),
                        Description: null,
                        Lines: [new CategorizeBankTransactionLineInput(accountId, 1234, null)]
                    ),
                    cancellationToken
                );
            if (result.IsFailure)
                throw new InvalidOperationException(result.Error!.ToString());
        }

        public async Task<SuggestionOutput?> InboxSuggestionAsync(
            BankTransactionId id,
            CancellationToken cancellationToken
        )
        {
            var page = await BankTransactions.ListAsync(
                0,
                200,
                BankTransactionListFilter.Inbox,
                null,
                cancellationToken
            );
            return page.Items.Single(r => r.Id == id).Suggestion;
        }

        private static CreateBankAccountInput OwnBankAccount(
            AccountId accountId,
            CurrencyCode currency
        ) =>
            new(
                Type: BankAccountType.Current,
                Iban: $"NL69INGB{RandomNumberGenerator.GetInt32(0, 1_000_000_000):D10}",
                AccountNumber: null,
                CardIdentifier: null,
                FundingBankAccountId: null,
                Bic: null,
                BankName: null,
                AccountHolderName: null,
                CurrencyCode: currency,
                ImporterKey: null,
                AccountId: accountId,
                CounterpartyId: null
            );
    }
}
