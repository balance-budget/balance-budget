using Balance.Data.Entities.Ids;
using Balance.Services.Suggestions;

namespace Balance.Tests.Services;

internal sealed class SuggestionEngineTests
{
    private static readonly SuggestionFingerprint Fingerprint = new(0, null, 0, null, 0, null);

    [Test]
    public async Task Normalize_keeps_lowercase_words_and_drops_digits_punctuation_and_single_letters()
    {
        var normalized = SuggestionText.Normalize("BEA, Apple Pay AH 1234 AMSTERDAM,PAS123 x");

        await Assert.That(normalized).IsEqualTo("bea apple pay ah amsterdam pas");
    }

    [Test]
    [Arguments("ALBERT HEIJN 1234", "Albert Heijn")]
    [Arguments("SOMECOMPANYBVNLD", "Somecompanybvnld")]
    [Arguments("Albert Heijn 1234", "Albert Heijn")]
    [Arguments("  KRUIDVAT  ,", "Kruidvat")]
    [Arguments(" 1234 ", null)]
    [Arguments(null, null)]
    public async Task CounterpartyName_cleans_a_statement_name(string? input, string? expected)
    {
        await Assert.That(SuggestionText.CounterpartyName(input)).IsEqualTo(expected);
    }

    [Test]
    public async Task Predict_votes_for_the_label_of_the_most_similar_rows()
    {
        var groceries = new AccountId(Guid.NewGuid());
        var fuel = new AccountId(Guid.NewGuid());
        var index = NeighborIndex<AccountId>.Build([
            Row("albert heijn", groceries),
            Row("albert heijn amsterdam", groceries),
            Row("albert heijn utrecht", groceries),
            Row("shell station", fuel),
            Row("shell tankstation", fuel),
        ]);

        var prediction = index.Predict(SuggestionText.Tokens("albert heijn rotterdam", null));

        await Assert.That(prediction.Ranked[0].Label).IsEqualTo(groceries);
        await Assert.That(prediction.Ranked[0].Votes).IsEqualTo(3);
        await Assert.That(prediction.Confidence).IsGreaterThan(0.5);
    }

    [Test]
    public async Task Predict_matches_spelling_variants_through_character_grams()
    {
        var groceries = new AccountId(Guid.NewGuid());
        var fuel = new AccountId(Guid.NewGuid());
        var index = NeighborIndex<AccountId>.Build([
            Row("albertheijn", groceries),
            Row("shell", fuel),
        ]);

        var prediction = index.Predict(SuggestionText.Tokens("albert heijn", null));

        await Assert.That(prediction.Ranked[0].Label).IsEqualTo(groceries);
    }

    [Test]
    public async Task Predict_returns_nothing_when_no_token_is_shared()
    {
        var index = NeighborIndex<AccountId>.Build([
            Row("albert heijn", new AccountId(Guid.NewGuid())),
        ]);

        var prediction = index.Predict(SuggestionText.Tokens("zz", null));

        await Assert.That(prediction.HasAnswer).IsFalse();
    }

    [Test]
    public async Task Cutoff_is_the_lowest_confidence_that_still_reaches_the_precision()
    {
        (double, bool)[] predictions = [(0.9, true), (0.8, true), (0.7, false), (0.6, true)];

        await Assert.That(SuggestionCalibration.Cutoff(predictions, 0.75)).IsEqualTo(0.6);
        await Assert.That(SuggestionCalibration.Cutoff(predictions, 0.96)).IsEqualTo(0.8);
    }

    [Test]
    public async Task Cutoff_never_splits_tied_confidences()
    {
        (double, bool)[] predictions = [(0.9, true), (0.9, false)];

        await Assert.That(SuggestionCalibration.Cutoff(predictions, 0.96)).IsNull();
    }

    [Test]
    public async Task Build_does_not_calibrate_below_the_minimum_history()
    {
        var examples = Examples(
            SuggestionIndex.CalibrationRows + SuggestionIndex.MinimumTrainingRows - 1
        );

        var index = SuggestionIndex.Build(examples, Fingerprint);

        await Assert.That(index.RowCount).IsEqualTo(examples.Count);
        await Assert.That(index.AccountCutoff).IsNull();
        await Assert.That(index.CounterpartyCutoff).IsNull();
    }

    [Test]
    public async Task Build_calibrates_both_targets_with_enough_history()
    {
        var examples = Examples(
            SuggestionIndex.CalibrationRows + SuggestionIndex.MinimumTrainingRows
        );

        var index = SuggestionIndex.Build(examples, Fingerprint);

        await Assert.That(index.AccountCutoff).IsNotNull();
        await Assert.That(index.CounterpartyCutoff).IsNotNull();
    }

    private static (IReadOnlyDictionary<string, double>, AccountId) Row(
        string text,
        AccountId label
    ) => (SuggestionText.Tokens(text, null), label);

    private static List<SuggestionExample> Examples(int count)
    {
        string[] merchants = ["albert heijn", "shell", "jumbo", "ns reizigers", "kruidvat"];
        var accounts = merchants.Select(_ => new AccountId(Guid.NewGuid())).ToArray();
        var counterparties = merchants.Select(_ => new CounterpartyId(Guid.NewGuid())).ToArray();
        return Enumerable
            .Range(0, count)
            .Select(i => new SuggestionExample(
                new SuggestionQuery(merchants[i % merchants.Length], null),
                accounts[i % merchants.Length],
                counterparties[i % merchants.Length]
            ))
            .ToList();
    }
}
