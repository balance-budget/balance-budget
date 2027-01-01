using System.Text;

namespace Balance.Services.Suggestions;

/// <summary>Text preparation for the Suggestion engine (ADR-0043).</summary>
internal static class SuggestionText
{
    private const double WordWeight = 1.0;
    private const double CharGramWeight = 0.5;
    private const int CharGramLength = 4;

    /// <summary>
    /// Lowercases letters and turns everything else into word breaks, dropping one-letter words,
    /// so card sequence numbers, dates and punctuation never distinguish two statement rows.
    /// </summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ');
        }

        return string.Join(
            ' ',
            builder
                .ToString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 2)
        );
    }

    /// <summary>
    /// The weighted tokens of a normalized text: every word, plus its character 4-grams (with
    /// word boundaries marked) at half weight so spelling variants of one merchant still meet.
    /// </summary>
    public static Dictionary<string, double> Tokens(string normalizedText, string? exactToken)
    {
        var tokens = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var word in normalizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            tokens[$"w:{word}"] = WordWeight;
            var padded = $"_{word}_";
            for (var i = 0; i + CharGramLength <= padded.Length; i++)
            {
                tokens.TryAdd($"c:{padded.Substring(i, CharGramLength)}", CharGramWeight);
            }
        }

        if (exactToken is not null)
            tokens[$"x:{exactToken}"] = WordWeight;

        return tokens;
    }

    /// <summary>
    /// A readable default name for a new Counterparty from a statement's counterparty name:
    /// digits dropped, whitespace collapsed, and ALL-CAPS text title-cased.
    /// <c>ALBERT HEIJN 1234</c> becomes <c>Albert Heijn</c>.
    /// </summary>
    public static string? CounterpartyName(string? statementName)
    {
        if (string.IsNullOrWhiteSpace(statementName))
            return null;

        var words = statementName
            .Select(c => char.IsDigit(c) ? ' ' : c)
            .Aggregate(new StringBuilder(), (b, c) => b.Append(c))
            .ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim(',', '.', '-', '*', '/', ':', ';'))
            .Where(w => w.Length > 0)
            .ToList();
        if (words.Count == 0)
            return null;

        var allCaps = words.All(w => !w.Any(char.IsLower));
        return string.Join(' ', allCaps ? words.Select(TitleCase) : words);
    }

    private static string TitleCase(string word)
    {
        var builder = new StringBuilder(word.Length);
        for (var i = 0; i < word.Length; i++)
        {
            builder.Append(
                i == 0 ? char.ToUpperInvariant(word[i]) : char.ToLowerInvariant(word[i])
            );
        }

        return builder.ToString();
    }
}
