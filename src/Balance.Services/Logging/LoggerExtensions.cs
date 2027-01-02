using Microsoft.Extensions.Logging;

namespace Balance.Services.Logging;

public static partial class LoggerExtensions
{
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Database optimization started at {DateTime}."
    )]
    public static partial void DatabaseOptimizationStarted(
        this ILogger logger,
        DateTimeOffset dateTime
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Database optimization finished at {DateTime}."
    )]
    public static partial void DatabaseOptimizationFinished(
        this ILogger logger,
        DateTimeOffset dateTime
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Suggestion index rebuilt from {RowCount} rows in {ElapsedMilliseconds} ms (Account cutoff {AccountCutoff}, Counterparty cutoff {CounterpartyCutoff})."
    )]
    public static partial void SuggestionIndexRebuilt(
        this ILogger logger,
        int rowCount,
        double? accountCutoff,
        double? counterpartyCutoff,
        long elapsedMilliseconds
    );
}
