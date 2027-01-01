using Balance.Configuration;
using Balance.Configuration.Helpers;
using Balance.Data;
using Balance.Services.Accounts;
using Balance.Services.BankAccounts;
using Balance.Services.BankTransactions;
using Balance.Services.Contracts;
using Balance.Services.Counterparties;
using Balance.Services.Currencies;
using Balance.Services.Dashboard;
using Balance.Services.Jobs;
using Balance.Services.JournalEntries;
using Balance.Services.Loans;
using Balance.Services.Outlook;
using Balance.Services.Reports;
using Balance.Services.Search;
using Balance.Services.Suggestions;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Balance.Services;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBalanceServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment
    )
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Only start the job scheduler when running in real environment
        if (!environment.IsIntegrationTest() && !environment.IsDesignTime())
            services.AddBalanceJobs(configuration);

        // The job scheduler registers the Quartz-backed trigger; without it, rebuild inline.
        services.TryAddScoped<
            ISuggestionIndexRebuildTrigger,
            InlineSuggestionIndexRebuildTrigger
        >();

        return services
            .AddBalanceConfiguration(configuration)
            .AddBalanceData(configuration, environment)
            .AddMemoryCache()
            .AddValidatorsFromAssemblyContaining<IServicesAssemblyMarker>(
                includeInternalTypes: true
            )
            .AddScoped<ICurrencyService, CurrencyService>()
            .AddScoped<AccountFactory>()
            .AddScoped<IAccountService, AccountService>()
            .AddScoped<IAccountBalanceService, AccountBalanceService>()
            .AddScoped<IRegisterService, RegisterService>()
            .AddScoped<ICounterpartyService, CounterpartyService>()
            .AddScoped<IAccountSuggestionService, AccountSuggestionService>()
            .AddScoped<IBankAccountService, BankAccountService>()
            .AddScoped<IBankTransactionService, BankTransactionService>()
            .AddScoped<IBankTransactionImportService, BankTransactionImportService>()
            .AddScoped<IBankStatementDetectionService, BankStatementDetectionService>()
            .AddScoped<
                IBankTransactionCategorizationService,
                BankTransactionCategorizationService
            >()
            .AddScoped<IBankTransactionAttachService, BankTransactionAttachService>()
            .AddScoped<IJournalEntryService, JournalEntryService>()
            .AddScoped<LoanReader>()
            .AddScoped<ILoanService, LoanService>()
            .AddScoped<ILoanProjectionService, LoanProjectionService>()
            .AddScoped<IJournalEntryTemplateService, JournalEntryTemplateService>()
            .AddScoped<IOutlookService, OutlookProjectionService>()
            .AddScoped<ISearchService, SearchService>()
            .AddScoped<IDashboardService, DashboardService>()
            .AddScoped<IReportsService, ReportsService>()
            .AddScoped<IDatabaseMaintenanceService, DatabaseMaintenanceService>()
            .AddSingleton<SuggestionIndexHolder>()
            .AddScoped<SuggestionIndexBuilder>()
            .AddScoped<SuggestionService>()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IApplicationVersionService, ApplicationVersionService>();
    }
}
