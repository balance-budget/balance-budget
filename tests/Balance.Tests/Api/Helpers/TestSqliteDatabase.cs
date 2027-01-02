using Balance.Configuration.Options;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Balance.Tests.Api.Helpers;

/// <summary>
/// A per-test SQLite database that lives entirely in memory, created as a copy of a template
/// that the real migrations build once per test run. A uniquely-named shared-cache in-memory
/// database exists only while at least one connection to it stays open, so the test holds this
/// keep-alive connection for its lifetime and disposes it when done, which drops the database.
/// The application under test opens its own connections to the same name through the connection
/// string and shares the data (<c>Cache=Shared</c>). Pooling is disabled so the database is
/// released deterministically rather than lingering in the connection pool.
/// </summary>
internal sealed class TestSqliteDatabase : IDisposable
{
    private static readonly Lazy<SqliteConnection> Template = new(CreateTemplate);

    private readonly SqliteConnection _keepAlive;

    private TestSqliteDatabase(string connectionString)
    {
        ConnectionString = connectionString;
        _keepAlive = new SqliteConnection(connectionString);
        _keepAlive.Open();

        using var template = new SqliteConnection(Template.Value.ConnectionString);
        template.Open();
        template.BackupDatabase(_keepAlive);
    }

    public string ConnectionString { get; }

    public static TestSqliteDatabase Create(string name) => new(InMemory(name));

    public void Dispose() => _keepAlive.Dispose();

    private static string InMemory(string name) =>
        $"Data Source={name};Mode=Memory;Cache=Shared;Pooling=False";

    private static SqliteConnection CreateTemplate()
    {
        var keepAlive = new SqliteConnection(InMemory($"balance-template-{Guid.NewGuid():N}"));
        keepAlive.Open();

        using var dbContext = TestDbContextFactory.Create(
            DatabaseProvider.Sqlite,
            keepAlive.ConnectionString
        );
        dbContext.Database.Migrate();
        return keepAlive;
    }
}
