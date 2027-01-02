using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Balance.Data.Helpers;

public static class DatabaseFacadeExtensions
{
    public static Task VacuumAsync(
        this DatabaseFacade databaseFacade,
        CancellationToken cancellationToken
    ) => databaseFacade.ExecuteSqlAsync($"VACUUM", cancellationToken);

    public static Task AnalyzeAsync(
        this DatabaseFacade databaseFacade,
        CancellationToken cancellationToken
    ) => databaseFacade.ExecuteSqlAsync($"ANALYZE", cancellationToken);
}
