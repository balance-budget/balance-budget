using Balance.Data.Helpers;
using Balance.Services.Contracts;

namespace Balance.Services.Helpers;

internal static class DbServiceErrorMapper
{
    public static async Task<Result<T>> ExecuteAndCatchAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var result = await action(cancellationToken);
            return new Result<T>(result);
        }
        catch (Exception ex) when (MapToError(ex) is { } error)
        {
            return error;
        }
    }

    private static ConflictError? MapToError(Exception exception)
    {
        if (exception.IsUniqueViolation())
            return new ConflictError(
                ErrorCodes.UniquenessConflict,
                "A conflicting record already exists."
            );

        if (exception.IsForeignKeyViolation())
            return new ConflictError(
                ErrorCodes.Referenced,
                "This record is still referenced by other records."
            );

        return null;
    }
}
