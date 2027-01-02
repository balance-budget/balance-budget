using System.Security.Claims;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Web.Auth;
using Balance.Web.Mappers;
using Balance.Web.Validation;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Auth;

internal static class AuthEndpoints
{
    public const string PathPrefix = "/auth";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(PathPrefix).WithTags("Auth");

        group
            .MapPost("/setup", SetupAsync)
            .AllowAnonymous()
            .DisableAntiforgery() // anonymous POST — no session to forge (ADR 0016)
            .WithValidation<SetupRequest>()
            .WithName("Setup");

        group
            .MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .DisableAntiforgery() // anonymous POST — no session to forge (ADR 0016)
            .WithValidation<LoginRequest>()
            .WithName("Login");

        group.MapPost("/logout", LogoutAsync).WithName("Logout");

        group.MapGet("/me", MeAsync).WithName("Me");

        group
            .MapPut("/me/preferences", UpdatePreferencesAsync)
            .WithValidation<UpdateUserPreferencesRequest>()
            .WithName("UpdateUserPreferences");
    }

    public static void MapAntiforgery(this IEndpointRouteBuilder app)
    {
        app.MapGet("/antiforgery/token", AntiforgeryTokenAsync)
            .AllowAnonymous()
            .WithTags("Auth")
            .WithName("AntiforgeryToken");
    }

    private static async Task<
        Results<
            NoContent,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > SetupAsync(
        [FromBody] SetupRequest request,
        [FromServices] IUserService userService,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.SetUpAsync(
            new CreateUserInput(request.Email, request.Password, request.DisplayName),
            request.SetupToken,
            cancellationToken
        );
        if (result.IsFailure)
            return new Result(result.Error).ToNoContent();

        // Sign the new user in immediately so the SPA can navigate straight to the app.
        var user = result.Value;
        await httpContext.SignInAsync(
            IdentityConstants.ApplicationScheme,
            BuildCookiePrincipal(user.Id, user.Email, user.Email)
        );
        return TypedResults.NoContent();
    }

    private static async Task<
        Results<NoContent, UnauthorizedHttpResult, ValidationProblem>
    > LoginAsync(
        [FromBody] LoginRequest request,
        [FromServices] UserManager<BalanceUser> userManager,
        [FromServices] SignInManager<BalanceUser> signInManager,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true
        );
        if (!result.Succeeded)
        {
            return TypedResults.Unauthorized();
        }

        await httpContext.SignInAsync(
            IdentityConstants.ApplicationScheme,
            BuildCookiePrincipal(user.Id, user.UserName ?? user.Email, user.Email)
        );
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> LogoutAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        _ = cancellationToken;
        await httpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<CurrentUserResponse>, UnauthorizedHttpResult>> MeAsync(
        HttpContext httpContext,
        [FromServices] IUserService userService,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.GetProfileAsync(
            httpContext.User.GetUserId(),
            cancellationToken
        );
        if (result.IsFailure)
            return TypedResults.Unauthorized();

        var user = result.Value;
        return TypedResults.Ok(
            new CurrentUserResponse(
                user.Id,
                user.Email,
                user.DisplayName,
                httpContext.User.Identity?.AuthenticationType ?? string.Empty,
                user.Language,
                user.DateFormat,
                user.NumberFormat,
                user.Theme
            )
        );
    }

    // PUT (replace) semantics: the SPA always sends the full preference set, so a null field
    // clears that preference back to the application default.
    private static async Task<
        Results<
            NoContent,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > UpdatePreferencesAsync(
        [FromBody] UpdateUserPreferencesRequest request,
        [FromServices] IUserService userService,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.UpdatePreferencesAsync(
            httpContext.User.GetUserId(),
            new UserPreferencesInput(
                request.Language,
                request.DateFormat,
                request.NumberFormat,
                request.Theme
            ),
            cancellationToken
        );
        return result.ToNoContent();
    }

    private static Ok<AntiforgeryTokenResponse> AntiforgeryTokenAsync(
        HttpContext httpContext,
        [FromServices] IAntiforgery antiforgery
    )
    {
        // ASP.NET Core's antiforgery uses a paired token: a HttpOnly cookie token (written
        // here as a Set-Cookie side effect) plus a request token that the client must echo
        // as the X-XSRF-TOKEN header on writes. The two values are cryptographically linked
        // but not equal — so the SPA needs the *request token* from the body, not the cookie.
        var tokens = antiforgery.GetAndStoreTokens(httpContext);
        return TypedResults.Ok(new AntiforgeryTokenResponse(tokens.RequestToken ?? string.Empty));
    }

    private static ClaimsPrincipal BuildCookiePrincipal(UserId id, string? name, string? email)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, id.Value.ToString()),
            new(ClaimTypes.Name, name ?? string.Empty),
            new(ClaimTypes.Email, email ?? string.Empty),
        };
        var identity = new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme);
        return new ClaimsPrincipal(identity);
    }
}
