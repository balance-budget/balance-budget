using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Balance.Data.Helpers;

public static class DbFunction
{
    /// <summary>
    /// Translates to <c>lower(matchExpression) LIKE lower(pattern) ESCAPE '\'</c> on every
    /// provider. Build <paramref name="pattern"/> with <see cref="LikePattern"/> so user input
    /// matches literally.
    /// </summary>
    public static bool CaseInsensitiveLike(string matchExpression, string pattern) =>
        throw new InvalidOperationException(
            CoreStrings.FunctionOnClient(nameof(CaseInsensitiveLike))
        );
}
