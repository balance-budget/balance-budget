using Balance.Configuration.Helpers;

namespace Balance.Web.Logging;

internal static class LoggingBuilderExtensions
{
    /// <summary>Single-line console output with timestamps in containers.</summary>
    public static ILoggingBuilder AddBalanceConsole(this ILoggingBuilder builder) =>
        RuntimeEnvironment.IsContainer
            ? builder.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = "HH:mm:ss ";
            })
            : builder.AddConsole();
}
