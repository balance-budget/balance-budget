using Balance.Configuration.Options;
using Balance.Tests.Api.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Balance.Tests.Data;

internal sealed class MigrationTests
{
    [Test]
    [Arguments(DatabaseProvider.Sqlite, "Data Source=:memory:")]
    [Arguments(DatabaseProvider.Postgres, "Host=localhost")]
    public async Task Every_model_change_has_a_migration(
        DatabaseProvider provider,
        string connectionString
    )
    {
        await using var dbContext = TestDbContextFactory.Create(provider, connectionString);

        await Assert.That(dbContext.Database.HasPendingModelChanges()).IsFalse();
    }
}
