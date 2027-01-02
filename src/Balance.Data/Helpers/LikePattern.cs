using System.Text;

namespace Balance.Data.Helpers;

/// <summary>
/// Builds patterns for <see cref="DbFunction.CaseInsensitiveLike"/> that match user input
/// literally, so a search for <c>50%</c> or <c>a_b</c> does not treat those characters as
/// wildcards.
/// </summary>
public static class LikePattern
{
    public const char EscapeCharacter = '\\';

    public static string Contains(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var pattern = new StringBuilder(value.Length + 2).Append('%');
        foreach (var c in value)
        {
            if (c is EscapeCharacter or '%' or '_')
                pattern.Append(EscapeCharacter);
            pattern.Append(c);
        }
        return pattern.Append('%').ToString();
    }
}
