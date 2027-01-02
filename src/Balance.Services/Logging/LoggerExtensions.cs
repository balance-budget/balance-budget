using Microsoft.Extensions.Logging;

namespace Balance.Services.Logging;

internal static partial class LoggerExtensions
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Database optimization started.")]
    public static partial void DatabaseOptimizationStarted(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database optimization finished.")]
    public static partial void DatabaseOptimizationFinished(this ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Suggestion index rebuilt from {RowCount} rows in {ElapsedMilliseconds} ms (Account cutoff {AccountCutoff}, Counterparty cutoff {CounterpartyCutoff})."
    )]
    public static partial void SuggestionIndexRebuilt(
        this ILogger logger,
        int rowCount,
        long elapsedMilliseconds,
        double? accountCutoff,
        double? counterpartyCutoff
    );
}
