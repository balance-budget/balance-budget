using System.Security.Claims;
using Balance.Data.Entities.Ids;

namespace Balance.Web.Auth;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// The signed-in user's id. Both authentication schemes always issue it, so a principal
    /// without one on an authorized endpoint is a programming error.
    /// </summary>
    public static UserId GetUserId(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var value)
            ? new UserId(value)
            : throw new InvalidOperationException("The principal carries no user id claim.");
    }
}
