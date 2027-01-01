using Balance.Data.Entities.Ids;

namespace Balance.Services.Suggestions;

/// <summary>A Counterparty label; <c>Id</c> is null for entries recorded without one.</summary>
internal readonly record struct CounterpartyLabel(CounterpartyId? Id);

/// <summary>
/// What the engine reads from a BankTransaction: its normalized counterparty name and
/// description, and the Counter-side BankAccount as an exact token for the Counterparty target.
/// </summary>
internal sealed record SuggestionQuery(string Text, BankAccountId? CounterSideBankAccountId)
{
    public static SuggestionQuery From(
        string? counterpartyName,
        string description,
        BankAccountId? counterSideBankAccountId
    ) =>
        new(
            $"{SuggestionText.Normalize(counterpartyName)} {SuggestionText.Normalize(description)}".Trim(),
            counterSideBankAccountId
        );
}

/// <summary>A confirmed row the engine learns from, in booking order.</summary>
internal sealed record SuggestionExample(
    SuggestionQuery Query,
    AccountId Account,
    CounterpartyId? Counterparty
);

/// <summary>
/// The in-memory Suggestion engine for one state of the ledger (ADR-0043): a neighbor index per
/// target, and per target the confidence cutoff that reached the calibration precision on the
/// most recent confirmed rows. A cutoff is null when there is too little history to calibrate;
/// nothing is pre-filled then.
/// </summary>
internal sealed class SuggestionIndex
{
    public const int CalibrationRows = 600;
    public const int MinimumTrainingRows = 250;
    public const double CalibrationPrecision = 0.96;

    private readonly NeighborIndex<AccountId> _accounts;
    private readonly NeighborIndex<CounterpartyLabel> _counterparties;

    private SuggestionIndex(
        SuggestionFingerprint fingerprint,
        NeighborIndex<AccountId> accounts,
        NeighborIndex<CounterpartyLabel> counterparties,
        double? accountCutoff,
        double? counterpartyCutoff
    )
    {
        Fingerprint = fingerprint;
        _accounts = accounts;
        _counterparties = counterparties;
        AccountCutoff = accountCutoff;
        CounterpartyCutoff = counterpartyCutoff;
    }

    public SuggestionFingerprint Fingerprint { get; }

    public double? AccountCutoff { get; }

    public double? CounterpartyCutoff { get; }

    public int RowCount => _accounts.Count;

    public static SuggestionIndex Build(
        IReadOnlyList<SuggestionExample> examples,
        SuggestionFingerprint fingerprint
    )
    {
        ArgumentNullException.ThrowIfNull(examples);

        double? accountCutoff = null;
        double? counterpartyCutoff = null;
        if (examples.Count >= CalibrationRows + MinimumTrainingRows)
        {
            var trainCount = examples.Count - CalibrationRows;
            var train = examples.Take(trainCount).ToList();
            var holdout = examples.Skip(trainCount).ToList();
            var accounts = BuildAccounts(train);
            var counterparties = BuildCounterparties(train);

            accountCutoff = SuggestionCalibration.Cutoff(
                Answered(holdout, e => accounts.Predict(AccountTokens(e.Query)), e => e.Account),
                CalibrationPrecision
            );
            counterpartyCutoff = SuggestionCalibration.Cutoff(
                Answered(
                    holdout,
                    e => counterparties.Predict(CounterpartyTokens(e.Query)),
                    e => new CounterpartyLabel(e.Counterparty)
                ),
                CalibrationPrecision
            );
        }

        return new SuggestionIndex(
            fingerprint,
            BuildAccounts(examples),
            BuildCounterparties(examples),
            accountCutoff,
            counterpartyCutoff
        );
    }

    public NeighborPrediction<AccountId> PredictAccount(SuggestionQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _accounts.Predict(AccountTokens(query));
    }

    public NeighborPrediction<CounterpartyLabel> PredictCounterparty(SuggestionQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _counterparties.Predict(CounterpartyTokens(query));
    }

    private static NeighborIndex<AccountId> BuildAccounts(IEnumerable<SuggestionExample> rows) =>
        NeighborIndex<AccountId>.Build(
            rows.Select(e =>
                    ((IReadOnlyDictionary<string, double>)AccountTokens(e.Query), e.Account)
                )
                .ToList()
        );

    private static NeighborIndex<CounterpartyLabel> BuildCounterparties(
        IEnumerable<SuggestionExample> rows
    ) =>
        NeighborIndex<CounterpartyLabel>.Build(
            rows.Select(e =>
                    (
                        (IReadOnlyDictionary<string, double>)CounterpartyTokens(e.Query),
                        new CounterpartyLabel(e.Counterparty)
                    )
                )
                .ToList()
        );

    private static Dictionary<string, double> AccountTokens(SuggestionQuery query) =>
        SuggestionText.Tokens(query.Text, exactToken: null);

    private static Dictionary<string, double> CounterpartyTokens(SuggestionQuery query) =>
        SuggestionText.Tokens(query.Text, query.CounterSideBankAccountId?.Value.ToString("N"));

    private static IEnumerable<(double Confidence, bool Correct)> Answered<TLabel>(
        IEnumerable<SuggestionExample> holdout,
        Func<SuggestionExample, NeighborPrediction<TLabel>> predict,
        Func<SuggestionExample, TLabel> truth
    ) =>
        holdout
            .Select(e => (Prediction: predict(e), Truth: truth(e)))
            .Where(p => p.Prediction.HasAnswer)
            .Select(p =>
                (
                    p.Prediction.Confidence,
                    EqualityComparer<TLabel>.Default.Equals(p.Prediction.Ranked[0].Label, p.Truth)
                )
            );
}
