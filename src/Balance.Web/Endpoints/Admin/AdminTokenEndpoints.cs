using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Web.Auth;
using Balance.Web.Mappers;
using Balance.Web.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Admin;

internal static class AdminTokenEndpoints
{
    public const string PathPrefix = "/admin/tokens";

    public static void MapAdminTokens(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(PathPrefix).WithTags("Admin / Tokens");
        group.MapGet("", ListAsync).WithName("ListTokens");
        group.MapPost("", CreateAsync).WithValidation<CreateTokenRequest>().WithName("CreateToken");
        group.MapPost("/{id}/revoke", RevokeAsync).WithName("RevokeToken");
    }

    private static async Task<Ok<IReadOnlyList<ApiTokenOutput>>> ListAsync(
        [FromServices] IApiTokenService apiTokenService,
        CancellationToken cancellationToken
    )
    {
        var tokens = await apiTokenService.ListAsync(cancellationToken);
        return TypedResults.Ok(tokens);
    }

    private static async Task<
        Results<
            Created<CreatedApiTokenOutput>,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > CreateAsync(
        [FromBody] CreateTokenRequest request,
        [FromServices] IApiTokenService apiTokenService,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var result = await apiTokenService.CreateAsync(
            httpContext.User.GetUserId(),
            new CreateApiTokenInput(request.Name, request.ExpiresAt),
            cancellationToken
        );
        return result.ToCreatedAt(PathPrefix, v => v.Metadata.Id.Value);
    }

    private static async Task<
        Results<
            NoContent,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > RevokeAsync(
        [FromRoute] ApiTokenId id,
        [FromServices] IApiTokenService apiTokenService,
        CancellationToken cancellationToken
    )
    {
        var result = await apiTokenService.RevokeAsync(id, cancellationToken);
        return result.ToNoContent();
    }
}
