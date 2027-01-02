using Balance.Configuration.Options;
using Balance.Data;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Balance.Tests.Api.Helpers;

/// <summary>Creates a <see cref="BalanceDbContext"/> outside the host, for either provider.</summary>
internal static class TestDbContextFactory
{
    public static BalanceDbContext Create(DatabaseProvider provider, string connectionString) =>
        new(
            new HostingEnvironment { EnvironmentName = "IntegrationTest" },
            NullLoggerFactory.Instance,
            Options.Create(
                new DatabaseOptions { Provider = provider, ConnectionString = connectionString }
            ),
            TimeProvider.System
        );
}
