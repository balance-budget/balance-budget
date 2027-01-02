using Balance.Configuration.Contracts;

namespace Balance.Configuration.Options;

public sealed class ReverseProxyOptions : IOptionsSection
{
    public static string Section => "ReverseProxy";

    public IReadOnlyList<string> KnownNetworks { get; init; } = [];
}
