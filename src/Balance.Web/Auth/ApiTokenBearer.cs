using System.Diagnostics.CodeAnalysis;
using Balance.Services.Contracts;

namespace Balance.Web.Auth;

internal static class ApiTokenBearer
{
    private const string BearerPrefix = "Bearer ";

    /// <summary>Reads a personal access token from <c>Authorization: Bearer bal_pat_…</c>.</summary>
    public static bool TryRead(HttpRequest request, [NotNullWhen(true)] out string? token)
    {
        ArgumentNullException.ThrowIfNull(request);

        token = null;
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.Ordinal))
            return false;

        var value = header[BearerPrefix.Length..].Trim();
        if (!value.StartsWith(ApiTokenFormat.Prefix, StringComparison.Ordinal))
            return false;

        token = value;
        return true;
    }
}
