using System.Security.Claims;
using System.Text.Encodings.Web;
using Balance.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Balance.Tests.Api.Helpers;

/// <summary>
/// Integration-test auth handler: every request becomes a synthetic authenticated user. The
/// principal's <c>AuthenticationType</c> is <see cref="AuthSchemes.ApiToken"/>, so the host
/// skips antiforgery for it as it does for personal access tokens, and tests can post JSON
/// without an XSRF token.
/// </summary>
internal sealed class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "TestAuth";
    public static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    )
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, TestUserId.ToString()),
            new Claim(ClaimTypes.Name, "tester@example.com"),
            new Claim(ClaimTypes.Email, "tester@example.com"),
        };
        var identity = new ClaimsIdentity(claims, AuthSchemes.ApiToken);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
