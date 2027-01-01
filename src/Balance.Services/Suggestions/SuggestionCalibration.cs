namespace Balance.Services.Suggestions;

internal static class SuggestionCalibration
{
    /// <summary>
    /// The lowest confidence whose predictions at or above it still reach
    /// <paramref name="precision"/>, maximizing how many rows qualify; <c>null</c> when no
    /// cutoff reaches it. A cutoff only ever falls between distinct confidences, so tied rows are
    /// accepted or refused together.
    /// </summary>
    public static double? Cutoff(
        IEnumerable<(double Confidence, bool Correct)> predictions,
        double precision
    )
    {
        var ordered = predictions.OrderByDescending(p => p.Confidence).ToList();
        var correct = 0;
        double? cutoff = null;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Correct)
                correct++;

            var isBoundary =
                i == ordered.Count - 1 || ordered[i + 1].Confidence < ordered[i].Confidence;
            if (isBoundary && correct >= precision * (i + 1))
                cutoff = ordered[i].Confidence;
        }

        return cutoff;
    }
}
