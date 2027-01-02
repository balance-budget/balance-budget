using Balance.Configuration.Options;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Balance.Data.Seeding;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Balance.Data;

public sealed class BalanceDbContext
    : IdentityUserContext<BalanceUser, UserId>,
        IDataProtectionKeyContext
{
    private readonly IHostEnvironment _environment;
    private readonly ILoggerFactory _loggerFactory;
    private readonly DatabaseOptions _options;
    private readonly TimeProvider _timeProvider;

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    public DbSet<Currency> Currencies { get; set; } = null!;

    public DbSet<Account> Accounts { get; set; } = null!;

    public DbSet<Counterparty> Counterparties { get; set; } = null!;

    public DbSet<BankAccount> BankAccounts { get; set; } = null!;

    public DbSet<BankTransaction> BankTransactions { get; set; } = null!;

    public DbSet<BankTransactionMetadataKey> BankTransactionMetadataKeys { get; set; } = null!;

    public DbSet<BankTransactionMetadataValue> BankTransactionMetadataValues { get; set; } = null!;

    public DbSet<JournalEntry> JournalEntries { get; set; } = null!;

    public DbSet<JournalLine> JournalLines { get; set; } = null!;

    public DbSet<Loan> Loans { get; set; } = null!;

    public DbSet<LoanPart> LoanParts { get; set; } = null!;

    public DbSet<LoanPartRatePeriod> LoanPartRatePeriods { get; set; } = null!;

    public DbSet<JournalEntryTemplate> JournalEntryTemplates { get; set; } = null!;

    public DbSet<ApiToken> ApiTokens { get; set; } = null!;

    public DatabaseProvider Provider => _options.Provider;

    public BalanceDbContext(
        IHostEnvironment environment,
        ILoggerFactory loggerFactory,
        IOptions<DatabaseOptions> options,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        _environment = environment;
        _loggerFactory = loggerFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default
    )
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Marks <paramref name="entity"/> as updated when only its children changed, so the next
    /// save stamps its <see cref="BaseEntity.UpdatedAt"/>.
    /// </summary>
    public void Touch(BaseEntity entity) =>
        Entry(entity).Property(e => e.UpdatedAt).IsModified = true;

    private void StampTimestamps()
    {
        ChangeTracker.DetectChanges();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    var createdAt = entry.Property(e => e.CreatedAt);
                    if (createdAt.CurrentValue == default)
                        createdAt.CurrentValue = now;
                    var updatedAt = entry.Property(e => e.UpdatedAt);
                    if (updatedAt.CurrentValue == default)
                        updatedAt.CurrentValue = createdAt.CurrentValue;
                    break;
                case EntityState.Modified:
                    entry.Property(e => e.UpdatedAt).CurrentValue = now;
                    break;
            }
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);

        // EnableSensitiveDataLogging writes EF parameter values into the log stream — useful
        // when debugging queries locally, but it means anything the app reads or writes
        // ends up in logs. Never run a Development host against production-shaped data.
        optionsBuilder
            .UseProvider(_options)
            .UseLoggerFactory(_loggerFactory)
            .EnableDetailedErrors(_environment.IsDevelopment())
            .EnableSensitiveDataLogging(_environment.IsDevelopment());

        // Development-only sample data, rebuilt every startup with dates anchored to now (ADR-0021).
        // Reference data stays on HasData; this runtime hook is the only EF-suggested way to express
        // "Development-only" and "current-dated", neither of which HasData can do. Invoked by the
        // startup MigrateAsync; the guard also keeps it out of IntegrationTest and design-time hosts.
        if (_environment.IsDevelopment())
        {
            var logger = _loggerFactory.CreateLogger("Balance.Data.Seeding");
            optionsBuilder.UseAsyncSeeding(
                (context, _, cancellationToken) =>
                    DevelopmentDataSeeder.SeedAsync(
                        (BalanceDbContext)context,
                        _timeProvider,
                        logger,
                        cancellationToken
                    )
            );
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

        configurationBuilder
            .Properties<AccountId>()
            .HaveConversion<AccountId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<ApiTokenId>()
            .HaveConversion<ApiTokenId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<BankAccountId>()
            .HaveConversion<BankAccountId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<BankTransactionId>()
            .HaveConversion<BankTransactionId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<BankTransactionMetadataKeyId>()
            .HaveConversion<BankTransactionMetadataKeyId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<CounterpartyId>()
            .HaveConversion<CounterpartyId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<CurrencyCode>()
            .HaveConversion<CurrencyCode.EfCoreValueConverter>();
        configurationBuilder
            .Properties<JournalEntryId>()
            .HaveConversion<JournalEntryId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<JournalEntryTemplateId>()
            .HaveConversion<JournalEntryTemplateId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<JournalLineId>()
            .HaveConversion<JournalLineId.EfCoreValueConverter>();
        configurationBuilder.Properties<LoanId>().HaveConversion<LoanId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<LoanPartId>()
            .HaveConversion<LoanPartId.EfCoreValueConverter>();
        configurationBuilder
            .Properties<LoanPartRatePeriodId>()
            .HaveConversion<LoanPartRatePeriodId.EfCoreValueConverter>();
        configurationBuilder.Properties<UserId>().HaveConversion<UserId.EfCoreValueConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(BalanceDbContext).Assembly);
        builder.AddCaseInsensitiveLike(_options.Provider);
        builder.ApplyProviderConventions(_options.Provider);
    }
}
