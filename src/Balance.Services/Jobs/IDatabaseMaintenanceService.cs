namespace Balance.Services.Jobs;

internal interface IDatabaseMaintenanceService
{
    Task OptimizeAsync(CancellationToken cancellationToken);
}
