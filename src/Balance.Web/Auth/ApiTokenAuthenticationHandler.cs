using System.Security.Claims;
using System.Text.Encodings.Web;
using Balance.Services.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Balance.Web.Auth;

internal sealed class ApiTokenAuthenticationHandler
    : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IApiTokenService _apiTokenService;

    public ApiTokenAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IApiTokenService apiTokenService
    )
        : base(options, logger, encoder)
    {
        _apiTokenService = apiTokenService;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!ApiTokenBearer.TryRead(Request, out var token))
            return AuthenticateResult.NoResult();

        var result = await _apiTokenService.AuthenticateAsync(token, Context.RequestAborted);
        if (result.IsFailure)
        {
            return AuthenticateResult.Fail(
                result.Error is InvariantError rejected ? rejected.Message : result.Error.Code
            );
        }

        var owner = result.Value;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, owner.UserId.Value.ToString()),
            new(ClaimTypes.Name, owner.UserName),
            new(ClaimTypes.Email, owner.Email),
            new("token_id", owner.TokenId.Value.ToString()),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, AuthSchemes.ApiToken));
        return AuthenticateResult.Success(
            new AuthenticationTicket(principal, AuthSchemes.ApiToken)
        );
    }
}
