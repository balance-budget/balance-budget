using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Web.Auth;
using Balance.Web.Mappers;
using Balance.Web.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Balance.Web.Endpoints.Admin;

internal static class AdminUserEndpoints
{
    public const string PathPrefix = "/admin/users";

    public static void MapAdminUsers(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(PathPrefix).WithTags("Admin / Users");
        group.MapGet("", ListAsync).WithName("ListUsers");
        group.MapPost("", CreateAsync).WithValidation<CreateUserRequest>().WithName("CreateUser");
        group.MapPost("/{id}/disable", DisableAsync).WithName("DisableUser");
        group.MapPost("/{id}/enable", EnableAsync).WithName("EnableUser");
    }

    private static async Task<Ok<IReadOnlyList<UserOutput>>> ListAsync(
        [FromServices] IUserService userService,
        CancellationToken cancellationToken
    )
    {
        var users = await userService.ListAsync(cancellationToken);
        return TypedResults.Ok(users);
    }

    private static async Task<
        Results<
            Created<UserOutput>,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > CreateAsync(
        [FromBody] CreateUserRequest request,
        [FromServices] IUserService userService,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.CreateAsync(
            new CreateUserInput(request.Email, request.Password, request.DisplayName),
            cancellationToken
        );
        return result.ToCreatedAt(PathPrefix, v => v.Id.Value);
    }

    private static async Task<
        Results<
            NoContent,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > DisableAsync(
        [FromRoute] UserId id,
        [FromServices] IUserService userService,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.DisableAsync(
            id,
            httpContext.User.GetUserId(),
            cancellationToken
        );
        return result.ToNoContent();
    }

    private static async Task<
        Results<
            NoContent,
            NotFound<ProblemDetails>,
            Conflict<ProblemDetails>,
            UnprocessableEntity<ProblemDetails>,
            ValidationProblem
        >
    > EnableAsync(
        [FromRoute] UserId id,
        [FromServices] IUserService userService,
        CancellationToken cancellationToken
    )
    {
        var result = await userService.EnableAsync(id, cancellationToken);
        return result.ToNoContent();
    }
}
