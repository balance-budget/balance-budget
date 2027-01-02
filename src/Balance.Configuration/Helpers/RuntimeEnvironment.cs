using System.Reflection;

namespace Balance.Configuration.Helpers;

/// <summary>Facts about the process the host runs in, independent of the hosting environment.</summary>
public static class RuntimeEnvironment
{
    public static bool IsContainer =>
        Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true";

    /// <summary>
    /// The app is being run to generate its OpenAPI document via
    /// <c>Microsoft.Extensions.ApiDescription.Server</c>, not to serve requests.
    /// </summary>
    public static bool IsDesignTime =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
