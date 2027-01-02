using Balance.Configuration.Helpers;
using Balance.Data.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Balance.Data.Helpers;

public static class HostExtensions
{
    public static async Task MigrateDatabaseAsync(
        this IHost host,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        var environment = host.Services.GetRequiredService<IHostEnvironment>();

        // Don't run migrations during design time runs
        if (environment.IsDesignTime())
            return;

        await using var scope = host.Services.CreateAsyncScope();

        var logger = scope.ServiceProvider.GetRequiredService<ILogger<IHost>>();
        var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();

        logger.DatabaseMigrationStarted();
        await dbContext.Database.MigrateAsync(cancellationToken);
        logger.DatabaseMigrationFinished();
    }
}
