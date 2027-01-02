using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Balance.Data.Helpers;

/// <summary>
/// Classifies constraint violations raised by either database provider, so callers can react
/// without knowing which provider is configured.
/// </summary>
public static class DbExceptionExtensions
{
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintForeignKey = 787;
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintTrigger = 1811;
    private const int SqliteConstraintUnique = 2067;

    public static bool IsUniqueViolation(this Exception exception) =>
        ProviderException(exception) switch
        {
            SqliteException
            {
                SqliteErrorCode: SqliteConstraint,
                SqliteExtendedErrorCode: SqliteConstraintUnique or SqliteConstraintPrimaryKey
            } => true,
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } => true,
            _ => false,
        };

    public static bool IsForeignKeyViolation(this Exception exception) =>
        ProviderException(exception) switch
        {
            SqliteException
            {
                SqliteErrorCode: SqliteConstraint,
                SqliteExtendedErrorCode: SqliteConstraintForeignKey or SqliteConstraintTrigger
            } => true,
            PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } => true,
            _ => false,
        };

    private static Exception ProviderException(Exception exception) =>
        exception is DbUpdateException { InnerException: { } inner } ? inner : exception;
}
