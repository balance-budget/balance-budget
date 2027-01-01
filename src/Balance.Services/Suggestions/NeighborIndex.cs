namespace Balance.Services.Suggestions;

/// <summary>One label's share of a nearest-neighbor vote.</summary>
internal readonly record struct NeighborVote<TLabel>(TLabel Label, double Confidence, int Votes);

/// <summary>
/// Votes for a query, best first. <see cref="Confidence"/> is the winner's vote share times the
/// similarity of the single nearest row, so agreement among distant rows stays low-confidence.
/// </summary>
internal sealed record NeighborPrediction<TLabel>(IReadOnlyList<NeighborVote<TLabel>> Ranked)
{
    public static readonly NeighborPrediction<TLabel> Empty = new([]);

    public bool HasAnswer => Ranked.Count > 0;

    public double Confidence => HasAnswer ? Ranked[0].Confidence : 0;
}

/// <summary>
/// An immutable TF-IDF index over labeled rows. A query is scored by cosine similarity against
/// every row sharing a token with it, and its 15 nearest rows vote, weighted by similarity
/// squared. Safe to query from several threads at once.
/// </summary>
internal sealed class NeighborIndex<TLabel>
    where TLabel : notnull
{
    private const int Neighbors = 15;

    private readonly Dictionary<string, (int Row, double Weight)[]> _postings;
    private readonly Dictionary<string, int> _documentFrequency;
    private readonly TLabel[] _labels;

    private NeighborIndex(
        Dictionary<string, (int Row, double Weight)[]> postings,
        Dictionary<string, int> documentFrequency,
        TLabel[] labels
    )
    {
        _postings = postings;
        _documentFrequency = documentFrequency;
        _labels = labels;
    }

    public int Count => _labels.Length;

    public static NeighborIndex<TLabel> Build(
        IReadOnlyList<(IReadOnlyDictionary<string, double> Tokens, TLabel Label)> rows
    )
    {
        ArgumentNullException.ThrowIfNull(rows);

        var documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (tokens, _) in rows)
        {
            foreach (var token in tokens.Keys)
            {
                documentFrequency[token] = documentFrequency.GetValueOrDefault(token) + 1;
            }
        }

        var postings = new Dictionary<string, List<(int, double)>>(StringComparer.Ordinal);
        for (var row = 0; row < rows.Count; row++)
        {
            foreach (var (token, weight) in Vector(rows[row].Tokens, documentFrequency, rows.Count))
            {
                if (!postings.TryGetValue(token, out var list))
                {
                    postings[token] = list = [];
                }

                list.Add((row, weight));
            }
        }

        return new NeighborIndex<TLabel>(
            postings.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal),
            documentFrequency,
            rows.Select(r => r.Label).ToArray()
        );
    }

    public NeighborPrediction<TLabel> Predict(IReadOnlyDictionary<string, double> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        var similarity = new Dictionary<int, double>();
        foreach (var (token, weight) in Vector(tokens, _documentFrequency, _labels.Length))
        {
            if (!_postings.TryGetValue(token, out var rows))
                continue;

            foreach (var (row, rowWeight) in rows)
            {
                similarity[row] = similarity.GetValueOrDefault(row) + weight * rowWeight;
            }
        }

        if (similarity.Count == 0)
            return NeighborPrediction<TLabel>.Empty;

        var nearest = similarity
            .OrderByDescending(s => s.Value)
            .ThenBy(s => s.Key)
            .Take(Neighbors)
            .ToList();
        var votes = nearest
            .GroupBy(n => _labels[n.Key])
            .Select(g => (Label: g.Key, Weight: g.Sum(n => n.Value * n.Value), Votes: g.Count()))
            .ToList();
        var total = votes.Sum(v => v.Weight);
        var topSimilarity = nearest[0].Value;
        return new NeighborPrediction<TLabel>(
            votes
                .Select(v => new NeighborVote<TLabel>(
                    v.Label,
                    v.Weight / total * topSimilarity,
                    v.Votes
                ))
                .OrderByDescending(v => v.Confidence)
                .ToList()
        );
    }

    private static List<(string Token, double Weight)> Vector(
        IReadOnlyDictionary<string, double> tokens,
        Dictionary<string, int> documentFrequency,
        int rowCount
    )
    {
        var vector = tokens
            .Select(t =>
                (
                    Token: t.Key,
                    Weight: t.Value
                        * (
                            Math.Log(
                                (rowCount + 1.0)
                                    / (documentFrequency.GetValueOrDefault(t.Key) + 1.0)
                            ) + 1.0
                        )
                )
            )
            .ToList();
        var norm = Math.Sqrt(vector.Sum(v => v.Weight * v.Weight));
        return norm == 0 ? [] : vector.Select(v => (v.Token, v.Weight / norm)).ToList();
    }
}
