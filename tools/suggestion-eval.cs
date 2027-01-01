#:project ../src/Balance.Data/Balance.Data.csproj
#:package Microsoft.ML
#:property PublishAot=false

// Offline evaluation of Suggestion engines against a real ledger. Replays categorized history in
// time order and prints a metrics-only Markdown report: no descriptions, names, or amounts, and
// Accounts appear only by Code. `--verbose <file>` writes misclassified rows to a local CSV.
//
//   dotnet run tools/suggestion-eval.cs -- --sqlite /path/to/balance.db
//   dotnet run tools/suggestion-eval.cs -- --postgres "Host=...;Database=...;Username=...;Password=..."
//
// Options: --months <n> (replay window, default 12), --threads <n> (trainer threads, default 2 to
// mimic a small NAS), --out <report.md>, --verbose <misses.csv>.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Balance.Configuration.Options;
using Balance.Data;
using Balance.Data.Entities.Enums;
using Balance.Data.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers;
using Microsoft.ML.Transforms.Text;

var options = EvalOptions.Parse(args);
var examples = await DataLoader.LoadAsync(options);
var report = new Report();

report.Profile(examples.Profile, options);
if (examples.Rows.Count < 200)
{
    report.Line("Not enough labeled examples to evaluate (need at least 200).");
    report.Write(options);
    return;
}

var resources = ResourceProbe.Run(examples.Rows, options);

var evaluation = new Replay(examples.Rows, options.Months, endMonthsAgo: 0);
var tuning = new Replay(examples.Rows, options.Months, endMonthsAgo: options.Months);
const FeatureSet counterpartyFeatures = FeatureSet.Text | FeatureSet.CounterSide;
var accountTuning = NeighborTuning.Run(tuning, Target.Account, FeatureSet.Text);
var counterpartyTuning = NeighborTuning.Run(tuning, Target.Counterparty, counterpartyFeatures);

var nnDefault = new CachedEngine(new NearestNeighborEngine(FeatureSet.Text));
var nnTuned = new CachedEngine(
    new NearestNeighborEngine(FeatureSet.Text, accountTuning[0].Tokens, accountTuning[0].Vote)
);
var mlText = new CachedEngine(new MlNetEngine(FeatureSet.Text, options.Threads));
var blendDefault = new BlendEngine(nnDefault, mlText);
var blendTuned = new BlendEngine(nnTuned, mlText);
var counterpartyDefault = new CachedEngine(new NearestNeighborEngine(counterpartyFeatures));
var counterpartyTuned = new CachedEngine(
    new NearestNeighborEngine(
        counterpartyFeatures,
        counterpartyTuning[0].Tokens,
        counterpartyTuning[0].Vote
    )
);

var accountEngines = new IEngine[]
{
    new BaselineEngine(),
    nnDefault,
    nnTuned,
    mlText,
    blendDefault,
    blendTuned,
};
var counterpartyEngines = new IEngine[]
{
    new BaselineEngine(),
    counterpartyDefault,
    counterpartyTuned,
};
var results = accountEngines
    .Select(e => evaluation.Run(e, Target.Account))
    .Concat(counterpartyEngines.Select(e => evaluation.Run(e, Target.Counterparty)))
    .ToList();

var calibrationEngines = accountEngines
    .Skip(1)
    .Select(e => (Engine: e, Target: Target.Account))
    .Concat(counterpartyEngines.Skip(1).Select(e => (Engine: e, Target: Target.Counterparty)));
var calibrations = (
    from c in calibrationEngines
    from holdoutMonths in Calibration.HoldoutMonths
    from holdoutPrecision in Calibration.HoldoutPrecisions
    select evaluation.Calibrate(c.Engine, c.Target, holdoutMonths, holdoutPrecision)
).ToList();

report.Resources(resources);
report.Tuning(accountTuning, counterpartyTuning, tuning.Description);
report.ReplayResults(results, evaluation.Description);
report.Calibration(calibrations, [nnTuned.Name, blendTuned.Name, counterpartyTuned.Name]);
report.PerAccount(results.Where(r => r.Target == Target.Account).ToList());

if (options.VerbosePath is { } verbosePath)
{
    Verbose.Write(verbosePath, results);
    await Console.Error.WriteLineAsync($"Misclassified rows written to {verbosePath}");
}

report.Write(options);

internal sealed class EvalOptions
{
    public DatabaseProvider Provider { get; private set; } = DatabaseProvider.Sqlite;
    public string ConnectionString { get; private set; } = "";
    public int Months { get; private set; } = 12;
    public int Threads { get; private set; } = 2;
    public string? OutPath { get; private set; }
    public string? VerbosePath { get; private set; }

    public static EvalOptions Parse(string[] args)
    {
        var options = new EvalOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() =>
                i + 1 < args.Length
                    ? args[++i]
                    : throw new ArgumentException($"Missing value for {args[i]}");

            switch (args[i])
            {
                case "--sqlite":
                    options.Provider = DatabaseProvider.Sqlite;
                    options.ConnectionString = $"Data Source={Next()};Mode=ReadOnly";
                    break;
                case "--postgres":
                    options.Provider = DatabaseProvider.Postgres;
                    options.ConnectionString = Next();
                    break;
                case "--months":
                    options.Months = int.Parse(Next(), CultureInfo.InvariantCulture);
                    break;
                case "--threads":
                    options.Threads = int.Parse(Next(), CultureInfo.InvariantCulture);
                    break;
                case "--out":
                    options.OutPath = Next();
                    break;
                case "--verbose":
                    options.VerbosePath = Next();
                    break;
                default:
                    throw new ArgumentException($"Unknown option {args[i]}");
            }
        }

        if (options.ConnectionString.Length == 0)
        {
            options.ConnectionString = $"Data Source={DbPathHelper.GetDbPath()};Mode=ReadOnly";
        }

        return options;
    }
}

[Flags]
internal enum FeatureSet
{
    None = 0,
    Text = 1,
    Keys = 2,
    OwnAccount = 4,
    Amount = 8,
    Day = 16,
    Metadata = 32,
    CounterSide = 64,
    All = Text | Keys | OwnAccount | Amount | Day | Metadata | CounterSide,
}

internal static class Calibration
{
    public static readonly int[] HoldoutMonths = [2, 4, 6];
    public static readonly double[] HoldoutPrecisions = [0.95, 0.96, 0.97];
}

internal static class FeatureSetExtensions
{
    private static readonly (FeatureSet Flag, string Name)[] Names =
    [
        (FeatureSet.Text, "text"),
        (FeatureSet.Keys, "mandate/creditor"),
        (FeatureSet.CounterSide, "counter-side"),
        (FeatureSet.OwnAccount, "own account"),
        (FeatureSet.Amount, "amount"),
        (FeatureSet.Day, "day"),
        (FeatureSet.Metadata, "metadata"),
    ];

    public static string Describe(this FeatureSet features) =>
        features switch
        {
            FeatureSet.All => "all",
            _ when features == (FeatureSet.All & ~FeatureSet.Text) => "all but text",
            _ => string.Join('+', Names.Where(n => features.HasFlag(n.Flag)).Select(n => n.Name)),
        };
}

/// <summary>One labeled example: a categorized BankTransaction and the Account it ended up on.</summary>
internal sealed record Example(
    int Index,
    DateOnly Date,
    string Text,
    string TextKey,
    string Mandate,
    string Creditor,
    string CounterSide,
    string OwnBankAccount,
    string AmountBucket,
    string DayBucket,
    IReadOnlyList<string> MetaTokens,
    string Label,
    string CounterpartyLabel,
    bool IsCard,
    string RawDescription
)
{
    public const string None = "-";

    public bool HasCounterSide => CounterSide != None;

    /// <summary>The Counter-side BankAccount names a Counterparty other than the one chosen.</summary>
    public bool IsProcessorLike => HasCounterSide && CounterSide != CounterpartyLabel;
}

internal sealed record DataProfile(
    int BankTransactions,
    int Inbox,
    int Dismissed,
    int SharedEntry,
    int SelfTransfer,
    int LoanManaged,
    int Split,
    int Unusable,
    int Labeled,
    int LabelAccounts,
    int PostableAccounts,
    int Counterparties,
    DateOnly? From,
    DateOnly? To,
    int WithMandate,
    int WithCreditor,
    int WithCounterSide,
    int Card
);

internal sealed record LoadedData(IReadOnlyList<Example> Rows, DataProfile Profile);

internal static class DataLoader
{
    public static async Task<LoadedData> LoadAsync(EvalOptions options)
    {
        await using var db = new BalanceDbContext(
            new ToolHostEnvironment(),
            NullLoggerFactory.Instance,
            Options.Create(
                new DatabaseOptions
                {
                    Provider = options.Provider,
                    ConnectionString = options.ConnectionString,
                }
            ),
            TimeProvider.System
        );

        var accounts = await db
            .Accounts.AsNoTracking()
            .Select(a => new
            {
                a.Id,
                a.Code,
                a.IsPostable,
            })
            .ToDictionaryAsync(a => a.Id);
        var bankAccounts = await db
            .BankAccounts.AsNoTracking()
            .Select(b => new
            {
                b.Id,
                b.Type,
                b.Iban,
                b.AccountNumber,
                b.CardIdentifier,
                b.AccountId,
                b.CounterpartyId,
            })
            .ToListAsync();
        var loanManaged = (await db.LoanParts.AsNoTracking().Select(p => p.AccountId).ToListAsync())
            .Concat(await db.Loans.AsNoTracking().Select(l => l.ParentAccountId).ToListAsync())
            .ToHashSet();

        var bankAccountById = bankAccounts.ToDictionary(b => b.Id);
        var ownedAccountIds = bankAccounts
            .Where(b => b.AccountId is not null)
            .Select(b => b.AccountId!.Value)
            .ToHashSet();
        var counterSideByIdentifier = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var bankAccount in bankAccounts)
        {
            var owner = bankAccount.AccountId is { } own
                ? $"own:{own.Value}"
                : bankAccount.CounterpartyId!.Value.Value.ToString();
            foreach (
                var identifier in new[]
                {
                    bankAccount.Iban,
                    bankAccount.AccountNumber,
                    bankAccount.CardIdentifier,
                }
            )
            {
                if (!string.IsNullOrEmpty(identifier))
                {
                    counterSideByIdentifier[identifier] = owner;
                }
            }
        }

        var transactions = await db
            .BankTransactions.AsNoTracking()
            .Select(b => new
            {
                b.Id,
                b.BankAccountId,
                b.BookingDate,
                b.Money,
                b.Description,
                b.CounterpartyName,
                b.CounterpartyAccountNumber,
                b.MandateId,
                b.SepaCreditorId,
                b.JournalEntryId,
                b.DismissedAt,
                Metadata = b
                    .Metadata.Where(m => m.StringValue != null)
                    .Select(m => new { m.Key!.Name, m.StringValue })
                    .ToList(),
            })
            .ToListAsync();

        var entryIds = transactions
            .Where(t => t.JournalEntryId is not null)
            .Select(t => t.JournalEntryId!.Value)
            .Distinct()
            .ToList();
        var entries = await db
            .JournalEntries.AsNoTracking()
            .Where(e => entryIds.Contains(e.Id))
            .Select(e => new
            {
                e.Id,
                e.CounterpartyId,
                Lines = e.Lines.Select(l => new { l.AccountId, l.LoanPartId }).ToList(),
            })
            .ToDictionaryAsync(e => e.Id);
        var referencesPerEntry = transactions
            .Where(t => t.JournalEntryId is not null)
            .GroupBy(t => t.JournalEntryId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        int inbox = 0,
            dismissed = 0,
            shared = 0,
            selfTransfer = 0,
            loan = 0,
            split = 0,
            unusable = 0;
        var rows = new List<Example>();
        foreach (var t in transactions.OrderBy(t => t.BookingDate).ThenBy(t => t.Id.Value))
        {
            if (t.DismissedAt is not null)
            {
                dismissed++;
                continue;
            }

            if (t.JournalEntryId is not { } entryId || !entries.TryGetValue(entryId, out var entry))
            {
                inbox++;
                continue;
            }

            if (referencesPerEntry[entryId] > 1)
            {
                shared++;
                continue;
            }

            var bankAccount = bankAccountById[t.BankAccountId];
            if (bankAccount.AccountId is not { } bankSideAccount)
            {
                unusable++;
                continue;
            }

            if (entry.Lines.Any(l => l.LoanPartId is not null || loanManaged.Contains(l.AccountId)))
            {
                loan++;
                continue;
            }

            var counterLines = entry.Lines.Where(l => l.AccountId != bankSideAccount).ToList();
            if (counterLines.Count == 0)
            {
                unusable++;
                continue;
            }

            if (counterLines.All(l => ownedAccountIds.Contains(l.AccountId)))
            {
                selfTransfer++;
                continue;
            }

            if (counterLines.Count > 1)
            {
                split++;
                continue;
            }

            var counterSide =
                t.CounterpartyAccountNumber is { } number
                && counterSideByIdentifier.TryGetValue(number, out var owner)
                    ? owner
                    : Example.None;
            if (counterSide.StartsWith("own:", StringComparison.Ordinal))
            {
                selfTransfer++;
                continue;
            }

            var description = t.Description;
            var name = t.CounterpartyName ?? "";
            var normalizedName = Text.Normalize(name);
            var normalizedDescription = Text.Normalize(description);
            rows.Add(
                new Example(
                    rows.Count,
                    t.BookingDate,
                    $"{normalizedName} {normalizedDescription}".Trim(),
                    normalizedName.Length > 0 ? normalizedName : normalizedDescription,
                    Text.KeyOrNone(t.MandateId),
                    Text.KeyOrNone(t.SepaCreditorId),
                    counterSide,
                    t.BankAccountId.Value.ToString(),
                    Text.AmountBucket(t.Money.Amount),
                    Text.DayBucket(t.BookingDate),
                    t.Metadata.Where(m => m.StringValue!.Length <= 40)
                        .Select(m => Text.MetaToken(m.Name, m.StringValue!))
                        .ToList(),
                    accounts[counterLines[0].AccountId].Code,
                    entry.CounterpartyId?.Value.ToString() ?? Example.None,
                    bankAccount.Type == BankAccountType.Card,
                    $"{name} | {description}"
                )
            );
        }

        var profile = new DataProfile(
            transactions.Count,
            inbox,
            dismissed,
            shared,
            selfTransfer,
            loan,
            split,
            unusable,
            rows.Count,
            rows.Select(r => r.Label).Distinct().Count(),
            accounts.Values.Count(a => a.IsPostable),
            rows.Select(r => r.CounterpartyLabel).Distinct().Count(),
            rows.Count > 0 ? rows[0].Date : null,
            rows.Count > 0 ? rows[^1].Date : null,
            rows.Count(r => r.Mandate != Example.None),
            rows.Count(r => r.Creditor != Example.None),
            rows.Count(r => r.HasCounterSide),
            rows.Count(r => r.IsCard)
        );
        return new LoadedData(rows, profile);
    }

    private sealed class ToolHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "suggestion-eval";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

internal static class Text
{
    public static string Normalize(string value)
    {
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
                .Where(t => t.Length >= 2)
        );
    }

    public static string KeyOrNone(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Example.None : value.Trim().ToUpperInvariant();

    public static string AmountBucket(long minorUnits)
    {
        var sign = minorUnits < 0 ? "out" : "in";
        var magnitude = Math.Abs(minorUnits) / 100.0;
        var bucket = magnitude < 1 ? 0 : (int)Math.Round(Math.Log10(magnitude) * 2);
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{bucket}");
    }

    public static string DayBucket(DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"d{(date.Day - 1) / 5}");

    public static string MetaToken(string key, string value) =>
        $"{Normalize(key).Replace(' ', '_')}={Normalize(value).Replace(' ', '_')}";
}

/// <summary>Ranked labels with scores; empty when the engine has nothing to suggest.</summary>
internal sealed record Prediction(IReadOnlyList<(string Label, float Score)> Ranked)
{
    public static readonly Prediction Empty = new([]);

    public bool HasAnswer => Ranked.Count > 0;
    public string? Top => HasAnswer ? Ranked[0].Label : null;
    public float Confidence => HasAnswer ? Ranked[0].Score : 0f;

    public bool InTop(string label, int k) => Ranked.Take(k).Any(r => r.Label == label);

    public static Prediction FromScores(IEnumerable<(string Label, float Score)> scores) =>
        new(scores.Where(s => s.Score > 0).OrderByDescending(s => s.Score).Take(3).ToList());
}

internal enum Target
{
    Account,
    Counterparty,
}

internal static class TargetExtensions
{
    public static string LabelOf(this Target task, Example example) =>
        task == Target.Account ? example.Label : example.CounterpartyLabel;
}

internal interface IEngine
{
    string Name { get; }

    /// <summary>Trains on <paramref name="train"/> and predicts every row of <paramref name="test"/>.</summary>
    IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    );
}

/// <summary>
/// Today's behavior: the Counter-side BankAccount's Counterparty, then the Account of that
/// Counterparty's most recent entry. Live, so it also learns from earlier rows of the test batch.
/// </summary>
internal sealed class BaselineEngine : IEngine
{
    public string Name => "Baseline";

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    )
    {
        var lastAccountByCounterparty = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in train)
        {
            lastAccountByCounterparty[row.CounterpartyLabel] = row.Label;
        }

        var predictions = new List<Prediction>(test.Count);
        foreach (var row in test)
        {
            if (!row.HasCounterSide)
            {
                predictions.Add(Prediction.Empty);
            }
            else if (task == Target.Counterparty)
            {
                predictions.Add(new Prediction([(row.CounterSide, 1f)]));
            }
            else
            {
                predictions.Add(
                    lastAccountByCounterparty.TryGetValue(row.CounterSide, out var account)
                        ? new Prediction([(account, 1f)])
                        : Prediction.Empty
                );
            }

            lastAccountByCounterparty[row.CounterpartyLabel] = row.Label;
        }

        return predictions;
    }
}

internal enum ConfidenceMode
{
    ShareTimesTopSimilarity,
    Share,
}

/// <summary>Index-time settings: which tokens a row produces.</summary>
internal sealed record TokenSettings(int CharMin, int CharMax, double CharWeight, bool WordBigrams)
{
    public static readonly TokenSettings Default = new(4, 4, 0.5, false);

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(CharMax == 0 ? "no chars" : CharMin == CharMax ? $"char{CharMin}" : $"char{CharMin}-{CharMax}")}{(CharMax == 0 ? "" : $"×{CharWeight:0.##}")}{(WordBigrams ? "+bigrams" : "")}"
        );
}

/// <summary>Query-time settings: how neighbors vote and how confident the winner is.</summary>
internal sealed record VoteSettings(int Neighbors, double Power, ConfidenceMode Mode)
{
    public static readonly VoteSettings Default = new(
        15,
        2,
        ConfidenceMode.ShareTimesTopSimilarity
    );

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"k{Neighbors} sim^{Power:0.##} {(Mode == ConfidenceMode.Share ? "share" : "share×top")}"
        );
}

internal sealed class NeighborIndex
{
    public required Dictionary<string, List<(int Doc, double Weight)>> Postings { get; init; }
    public required Dictionary<string, int> DocumentFrequency { get; init; }
    public required string[] Labels { get; init; }

    public double Idf(string token) =>
        Math.Log((Labels.Length + 1.0) / (DocumentFrequency.GetValueOrDefault(token) + 1.0)) + 1.0;
}

/// <summary>
/// No machine learning: TF-IDF cosine similarity over words, character n-grams and exact key
/// tokens, then a similarity-weighted vote among the nearest neighbors.
/// </summary>
internal sealed class NearestNeighborEngine : IEngine
{
    public const int MaxNeighbors = 40;

    private readonly FeatureSet _features;
    private readonly TokenSettings _tokens;
    private readonly VoteSettings _vote;

    public NearestNeighborEngine(FeatureSet features)
        : this(features, TokenSettings.Default, VoteSettings.Default) { }

    public NearestNeighborEngine(FeatureSet features, TokenSettings tokens, VoteSettings vote)
    {
        _features = features;
        _tokens = tokens;
        _vote = vote;
    }

    public string Name =>
        _tokens == TokenSettings.Default && _vote == VoteSettings.Default
            ? $"NN [{_features.Describe()}]"
            : $"NN [{_features.Describe()}; {_tokens}; {_vote}]";

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    ) => Predict(Build(train, task), test);

    public NeighborIndex Build(IReadOnlyList<Example> train, Target task)
    {
        var trainTokens = train.Select(Tokens).ToList();
        var documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tokens in trainTokens)
        {
            foreach (var token in tokens.Keys)
            {
                documentFrequency[token] = documentFrequency.GetValueOrDefault(token) + 1;
            }
        }

        var index = new NeighborIndex
        {
            Postings = new Dictionary<string, List<(int, double)>>(StringComparer.Ordinal),
            DocumentFrequency = documentFrequency,
            Labels = train.Select(r => task.LabelOf(r)).ToArray(),
        };
        for (var doc = 0; doc < trainTokens.Count; doc++)
        {
            foreach (var (token, weight) in Vector(trainTokens[doc], index.Idf))
            {
                if (!index.Postings.TryGetValue(token, out var list))
                {
                    index.Postings[token] = list = [];
                }

                list.Add((doc, weight));
            }
        }

        return index;
    }

    public IReadOnlyList<Prediction> Predict(NeighborIndex index, IReadOnlyList<Example> test)
    {
        var scores = new double[index.Labels.Length];
        return test.Select(row => Vote(Nearest(index, row, scores), _vote)).ToList();
    }

    /// <summary>The up to <see cref="MaxNeighbors"/> most similar training rows, best first.</summary>
    public List<(string Label, double Similarity)> Nearest(
        NeighborIndex index,
        Example row,
        double[] scores
    )
    {
        var touched = new List<int>();
        foreach (var (token, weight) in Vector(Tokens(row), index.Idf))
        {
            if (!index.Postings.TryGetValue(token, out var list))
            {
                continue;
            }

            foreach (var (doc, docWeight) in list)
            {
                if (scores[doc] == 0)
                {
                    touched.Add(doc);
                }

                scores[doc] += weight * docWeight;
            }
        }

        var nearest = touched
            .Select(doc => (Label: index.Labels[doc], Similarity: scores[doc]))
            .OrderByDescending(n => n.Similarity)
            .Take(MaxNeighbors)
            .ToList();
        foreach (var doc in touched)
        {
            scores[doc] = 0;
        }

        return nearest;
    }

    public static Prediction Vote(
        IReadOnlyList<(string Label, double Similarity)> nearest,
        VoteSettings settings
    )
    {
        if (nearest.Count == 0)
        {
            return Prediction.Empty;
        }

        var votes = nearest
            .Take(settings.Neighbors)
            .GroupBy(n => n.Label)
            .Select(g => (Label: g.Key, Weight: g.Sum(n => Math.Pow(n.Similarity, settings.Power))))
            .ToList();
        var total = votes.Sum(v => v.Weight);
        var scale = settings.Mode == ConfidenceMode.Share ? 1.0 : nearest[0].Similarity;
        return Prediction.FromScores(
            votes.Select(v => (v.Label, (float)(v.Weight / total * scale)))
        );
    }

    private Dictionary<string, double> Tokens(Example row)
    {
        var tokens = new Dictionary<string, double>(StringComparer.Ordinal);
        if (_features.HasFlag(FeatureSet.Text))
        {
            var words = row.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var w = 0; w < words.Length; w++)
            {
                tokens[$"w:{words[w]}"] = 1.0;
                if (_tokens.WordBigrams && w + 1 < words.Length)
                {
                    tokens[$"b:{words[w]} {words[w + 1]}"] = 1.0;
                }

                var padded = $"_{words[w]}_";
                for (var n = _tokens.CharMin; n >= 1 && n <= _tokens.CharMax; n++)
                {
                    for (var i = 0; i + n <= padded.Length; i++)
                    {
                        tokens[$"c:{padded.Substring(i, n)}"] = _tokens.CharWeight;
                    }
                }
            }
        }

        void AddKey(FeatureSet feature, string prefix, string value)
        {
            if (_features.HasFlag(feature) && value != Example.None)
            {
                tokens[$"{prefix}:{value}"] = 1.0;
            }
        }

        AddKey(FeatureSet.Keys, "mandate", row.Mandate);
        AddKey(FeatureSet.Keys, "creditor", row.Creditor);
        AddKey(FeatureSet.CounterSide, "counterside", row.CounterSide);
        AddKey(FeatureSet.OwnAccount, "own", row.OwnBankAccount);
        AddKey(FeatureSet.Amount, "amount", row.AmountBucket);
        AddKey(FeatureSet.Day, "day", row.DayBucket);
        if (_features.HasFlag(FeatureSet.Metadata))
        {
            foreach (var token in row.MetaTokens)
            {
                tokens[$"meta:{token}"] = 1.0;
            }
        }

        return tokens;
    }

    private static List<(string Token, double Weight)> Vector(
        Dictionary<string, double> tokens,
        Func<string, double> idf
    )
    {
        var vector = tokens.Select(t => (Token: t.Key, Weight: t.Value * idf(t.Key))).ToList();
        var norm = Math.Sqrt(vector.Sum(v => v.Weight * v.Weight));
        return norm == 0 ? [] : vector.Select(v => (v.Token, v.Weight / norm)).ToList();
    }
}

internal sealed record TuningResult(
    Target Target,
    FeatureSet Features,
    TokenSettings Tokens,
    VoteSettings Vote,
    Metrics Metrics
);

/// <summary>
/// Grid search over nearest-neighbor settings on a tuning window. The neighbor list is computed
/// once per row and index, then every vote setting is derived from it.
/// </summary>
internal static class NeighborTuning
{
    private static readonly TokenSettings[] TokenGrid =
    [
        new(0, 0, 0, false),
        new(0, 0, 0, true),
        .. new[] { (3, 3), (4, 4), (5, 5), (3, 5) }.SelectMany(range =>
            new[] { 0.5, 1.0 }.SelectMany(weight =>
                new[] { false, true }.Select(bigrams => new TokenSettings(
                    range.Item1,
                    range.Item2,
                    weight,
                    bigrams
                ))
            )
        ),
    ];

    private static readonly VoteSettings[] VoteGrid =
    [
        .. new[] { 5, 10, 15, 20, 40 }.SelectMany(k =>
            new[] { 1.0, 2.0, 4.0 }.SelectMany(power =>
                new[] { ConfidenceMode.ShareTimesTopSimilarity, ConfidenceMode.Share }.Select(
                    mode => new VoteSettings(k, power, mode)
                )
            )
        ),
    ];

    public static List<TuningResult> Run(Replay tuning, Target target, FeatureSet features)
    {
        var scored = new Dictionary<(TokenSettings, VoteSettings), List<Scored>>();
        foreach (var tokens in TokenGrid)
        {
            Console.Error.WriteLine($"Tuning {target}: {tokens}");
            var engine = new NearestNeighborEngine(features, tokens, VoteSettings.Default);
            foreach (var (_, train, test) in tuning.Folds)
            {
                var index = engine.Build(train, target);
                var buffer = new double[train.Count];
                foreach (var row in test)
                {
                    var nearest = engine.Nearest(index, row, buffer);
                    foreach (var vote in VoteGrid)
                    {
                        if (!scored.TryGetValue((tokens, vote), out var list))
                        {
                            scored[(tokens, vote)] = list = [];
                        }

                        list.Add(
                            new Scored(
                                row,
                                NearestNeighborEngine.Vote(nearest, vote),
                                target.LabelOf(row),
                                false
                            )
                        );
                    }
                }
            }
        }

        return scored
            .Select(s => new TuningResult(
                target,
                features,
                s.Key.Item1,
                s.Key.Item2,
                Metrics.Of(s.Value)
            ))
            .OrderByDescending(r => r.Metrics.Coverage[1].Coverage)
            .ThenByDescending(r => r.Metrics.Top1)
            .ToList();
    }
}

internal sealed class MlInput
{
    public string Text { get; set; } = "";
    public string Mandate { get; set; } = "";
    public string Creditor { get; set; } = "";
    public string CounterSide { get; set; } = "";
    public string Own { get; set; } = "";
    public string Amount { get; set; } = "";
    public string Day { get; set; } = "";
    public string Meta { get; set; } = "";
    public string Label { get; set; } = "";

    public static MlInput From(Example row, Target task) =>
        new()
        {
            Text = row.Text.Length > 0 ? row.Text : Example.None,
            Mandate = row.Mandate,
            Creditor = row.Creditor,
            CounterSide = row.CounterSide,
            Own = row.OwnBankAccount,
            Amount = row.AmountBucket,
            Day = row.DayBucket,
            Meta = row.MetaTokens.Count > 0 ? string.Join(' ', row.MetaTokens) : Example.None,
            Label = task.LabelOf(row),
        };
}

internal sealed class MlOutput
{
    public float[] Score { get; set; } = [];
}

/// <summary>
/// ML.NET multiclass text classification: <c>FeaturizeText</c> (word 1-2-grams and character
/// 4-grams) plus one-hot encoded key columns, trained with <c>SdcaMaximumEntropy</c>.
/// </summary>
internal sealed class MlNetEngine : IEngine
{
    private readonly FeatureSet _features;
    private readonly int _threads;

    public MlNetEngine(FeatureSet features, int threads)
    {
        _features = features;
        _threads = threads;
    }

    public string Name => $"ML [{_features.Describe()}]";

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    )
    {
        if (train.Select(r => task.LabelOf(r)).Distinct().Count() < 2)
        {
            return test.Select(_ => Prediction.Empty).ToList();
        }

        var (context, model) = Train(train, task);
        var transformed = model.Transform(
            context.Data.LoadFromEnumerable(test.Select(r => MlInput.From(r, task)))
        );
        var slotNames = default(VBuffer<ReadOnlyMemory<char>>);
        transformed.Schema["Score"].GetSlotNames(ref slotNames);
        var labels = slotNames.DenseValues().Select(s => s.ToString()).ToArray();
        return context
            .Data.CreateEnumerable<MlOutput>(transformed, reuseRowObject: false)
            .Select(o => Prediction.FromScores(o.Score.Select((s, i) => (labels[i], s))))
            .ToList();
    }

    public (MLContext Context, ITransformer Model) Train(IReadOnlyList<Example> train, Target task)
    {
        var context = new MLContext(seed: 0);
        var data = context.Data.LoadFromEnumerable(train.Select(r => MlInput.From(r, task)));
        var (pipeline, columns) = Features(context);
        var trainer = context.MulticlassClassification.Trainers.SdcaMaximumEntropy(
            new SdcaMaximumEntropyMulticlassTrainer.Options { NumberOfThreads = _threads }
        );
        var estimator = context
            .Transforms.Conversion.MapValueToKey("Label")
            .Append(pipeline)
            .Append(context.Transforms.Concatenate("Features", columns))
            .Append(trainer);
        return (context, estimator.Fit(data));
    }

    private (IEstimator<ITransformer> Pipeline, string[] Columns) Features(MLContext context)
    {
        IEstimator<ITransformer> pipeline = new EstimatorChain<ITransformer>();
        var columns = new List<string>();
        if (_features.HasFlag(FeatureSet.Text))
        {
            pipeline = pipeline.Append(
                context.Transforms.Text.FeaturizeText(
                    "TextFeatures",
                    new TextFeaturizingEstimator.Options
                    {
                        WordFeatureExtractor = new WordBagEstimator.Options
                        {
                            NgramLength = 2,
                            UseAllLengths = true,
                        },
                        CharFeatureExtractor = new WordBagEstimator.Options
                        {
                            NgramLength = 4,
                            UseAllLengths = false,
                        },
                        StopWordsRemoverOptions = null,
                    },
                    nameof(MlInput.Text)
                )
            );
            columns.Add("TextFeatures");
        }

        var categorical = new List<string>();
        if (_features.HasFlag(FeatureSet.Keys))
        {
            categorical.AddRange([nameof(MlInput.Mandate), nameof(MlInput.Creditor)]);
        }

        if (_features.HasFlag(FeatureSet.CounterSide))
        {
            categorical.Add(nameof(MlInput.CounterSide));
        }

        if (_features.HasFlag(FeatureSet.OwnAccount))
        {
            categorical.Add(nameof(MlInput.Own));
        }

        if (_features.HasFlag(FeatureSet.Amount))
        {
            categorical.Add(nameof(MlInput.Amount));
        }

        if (_features.HasFlag(FeatureSet.Day))
        {
            categorical.Add(nameof(MlInput.Day));
        }

        if (categorical.Count > 0)
        {
            pipeline = pipeline.Append(
                context.Transforms.Categorical.OneHotEncoding(
                    categorical.Select(c => new InputOutputColumnPair($"{c}Hot", c)).ToArray()
                )
            );
            columns.AddRange(categorical.Select(c => $"{c}Hot"));
        }

        if (_features.HasFlag(FeatureSet.Metadata))
        {
            pipeline = pipeline.Append(
                context.Transforms.Text.FeaturizeText(
                    "MetaFeatures",
                    new TextFeaturizingEstimator.Options
                    {
                        WordFeatureExtractor = new WordBagEstimator.Options { NgramLength = 1 },
                        CharFeatureExtractor = null,
                        CaseMode = TextNormalizingEstimator.CaseMode.None,
                        KeepPunctuations = true,
                        StopWordsRemoverOptions = null,
                    },
                    nameof(MlInput.Meta)
                )
            );
            columns.Add("MetaFeatures");
        }

        return (pipeline, columns.ToArray());
    }
}

/// <summary>Averages the score distributions of two engines into one Suggestion.</summary>
internal sealed class BlendEngine : IEngine
{
    private readonly IEngine _first;
    private readonly IEngine _second;

    public BlendEngine(IEngine first, IEngine second)
    {
        _first = first;
        _second = second;
    }

    public string Name => $"Blend ({_first.Name} + {_second.Name})";

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    ) =>
        _first
            .TrainAndPredict(train, test, task)
            .Zip(_second.TrainAndPredict(train, test, task))
            .Select(p =>
                Prediction.FromScores(
                    p.First.Ranked.Concat(p.Second.Ranked)
                        .GroupBy(r => r.Label)
                        .Select(g => (g.Key, g.Sum(r => r.Score) / 2))
                )
            )
            .ToList();
}

/// <summary>
/// Memoizes predictions per (training prefix, test batch, target) so an engine that appears
/// alone, inside a blend, and in calibration is trained once per fold.
/// </summary>
internal sealed class CachedEngine : IEngine
{
    private readonly IEngine _inner;
    private readonly Dictionary<(int, int, int, int, Target), IReadOnlyList<Prediction>> _cache =
    [];

    public CachedEngine(IEngine inner)
    {
        _inner = inner;
    }

    public string Name => _inner.Name;

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    )
    {
        var key = (
            train.Count,
            train.Count > 0 ? train[^1].Index : -1,
            test.Count,
            test.Count > 0 ? test[0].Index : -1,
            task
        );
        if (!_cache.TryGetValue(key, out var predictions))
        {
            Console.Error.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Name} / {task}: {train.Count} train, {test.Count} test"
                )
            );
            _cache[key] = predictions = _inner.TrainAndPredict(train, test, task);
        }

        return predictions;
    }
}

/// <summary>One scored test row.</summary>
internal sealed record Scored(Example Row, Prediction Prediction, string Truth, bool Novel);

internal sealed record EngineResult(string Engine, Target Target, IReadOnlyList<Scored> Rows);

internal sealed record CalibratedMonth(
    DateOnly Month,
    int HoldoutRows,
    float? Threshold,
    int TestRows,
    int Prefilled,
    int PrefilledCorrect
);

internal sealed record CalibrationResult(
    string Engine,
    Target Target,
    int HoldoutMonths,
    double HoldoutPrecision,
    double OracleCoverage,
    IReadOnlyList<CalibratedMonth> Months
);

/// <summary>
/// Time-ordered replay: for each of the last N months, train on everything before the month and
/// predict the month. Mirrors a model retrained between monthly import sessions.
/// </summary>
internal sealed class Replay
{
    public const double ReportedPrecision = 0.95;
    public const int MinimumHoldoutRows = 100;

    private readonly IReadOnlyList<Example> _rows;
    private readonly List<(DateOnly Start, List<Example> Train, List<Example> Test)> _folds;

    public Replay(IReadOnlyList<Example> rows, int months, int endMonthsAgo)
    {
        _rows = rows;
        var lastDate = rows[^1].Date;
        var lastMonth = new DateOnly(lastDate.Year, lastDate.Month, 1).AddMonths(-endMonthsAgo);
        var firstMonth = lastMonth.AddMonths(-(months - 1));
        _folds = [];
        for (var month = firstMonth; month <= lastMonth; month = month.AddMonths(1))
        {
            var start = month;
            var end = month.AddMonths(1);
            var train = rows.Where(r => r.Date < start).ToList();
            var test = rows.Where(r => r.Date >= start && r.Date < end).ToList();
            if (train.Count >= 50 && test.Count > 0)
            {
                _folds.Add((start, train, test));
            }
        }
    }

    public IReadOnlyList<(DateOnly Start, List<Example> Train, List<Example> Test)> Folds => _folds;

    public string Description =>
        _folds.Count == 0
            ? "no folds"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{_folds.Count} monthly folds, {_folds[0].Start:yyyy-MM} to {_folds[^1].Start:yyyy-MM}, {_folds.Sum(f => f.Test.Count)} test rows"
            );

    public EngineResult Run(IEngine engine, Target task)
    {
        var scored = new List<Scored>();
        foreach (var (_, train, test) in _folds)
        {
            var seen = train.Select(r => r.TextKey).ToHashSet(StringComparer.Ordinal);
            var predictions = engine.TrainAndPredict(train, test, task);
            scored.AddRange(
                test.Select(
                    (row, i) =>
                        new Scored(
                            row,
                            predictions[i],
                            task.LabelOf(row),
                            !seen.Contains(row.TextKey)
                        )
                )
            );
        }

        return new EngineResult(engine.Name, task, scored);
    }

    /// <summary>
    /// Simulates per-install calibration: before each month, train on everything older than the
    /// holdout window, pick the cutoff that reaches <paramref name="holdoutPrecision"/> on the
    /// window, then apply that cutoff to the month's real predictions.
    /// </summary>
    public CalibrationResult Calibrate(
        IEngine engine,
        Target task,
        int holdoutMonths,
        double holdoutPrecision
    )
    {
        var months = new List<CalibratedMonth>();
        foreach (var (start, train, test) in _folds)
        {
            var holdoutStart = start.AddMonths(-holdoutMonths);
            var calibrationTrain = _rows.Where(r => r.Date < holdoutStart).ToList();
            var holdout = _rows.Where(r => r.Date >= holdoutStart && r.Date < start).ToList();
            float? threshold = null;
            if (holdout.Count >= MinimumHoldoutRows && calibrationTrain.Count >= 50)
            {
                var holdoutPredictions = engine.TrainAndPredict(calibrationTrain, holdout, task);
                threshold = Metrics
                    .BestThreshold(
                        holdout
                            .Select(
                                (r, i) =>
                                    new Scored(r, holdoutPredictions[i], task.LabelOf(r), false)
                            )
                            .ToList(),
                        holdoutPrecision
                    )
                    ?.Threshold;
            }

            var predictions = engine.TrainAndPredict(train, test, task);
            var prefilled = test.Select((r, i) => (Row: r, Prediction: predictions[i]))
                .Where(p =>
                    threshold is { } t && p.Prediction.HasAnswer && p.Prediction.Confidence >= t
                )
                .ToList();
            months.Add(
                new CalibratedMonth(
                    start,
                    holdout.Count,
                    threshold,
                    test.Count,
                    prefilled.Count,
                    prefilled.Count(p => p.Prediction.Top == task.LabelOf(p.Row))
                )
            );
        }

        return new CalibrationResult(
            engine.Name,
            task,
            holdoutMonths,
            holdoutPrecision,
            Metrics.Of(Run(engine, task).Rows).Coverage[1].Coverage,
            months
        );
    }
}

internal sealed record Metrics(
    int Total,
    double Answered,
    double Top1,
    double Top3,
    IReadOnlyList<(double Target, double Coverage, double Threshold)> Coverage
)
{
    public static readonly double[] Targets = [0.90, 0.95, 0.98];

    /// <summary>
    /// The lowest confidence cutoff whose pre-filled rows still reach <paramref name="target"/>
    /// precision, maximizing coverage; <c>null</c> when no cutoff does.
    /// </summary>
    public static (double Coverage, float Threshold)? BestThreshold(
        IReadOnlyList<Scored> rows,
        double target
    )
    {
        var ordered = rows.Where(r => r.Prediction.HasAnswer)
            .OrderByDescending(r => r.Prediction.Confidence)
            .ToList();
        int correct = 0,
            best = 0;
        var threshold = 0f;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Prediction.Top == ordered[i].Truth)
            {
                correct++;
            }

            var isBoundary =
                i == ordered.Count - 1
                || ordered[i + 1].Prediction.Confidence < ordered[i].Prediction.Confidence;
            if (isBoundary && correct >= target * (i + 1))
            {
                best = i + 1;
                threshold = ordered[i].Prediction.Confidence;
            }
        }

        return best == 0 ? null : ((double)best / rows.Count, threshold);
    }

    public static Metrics Of(IReadOnlyList<Scored> rows)
    {
        if (rows.Count == 0)
        {
            return new Metrics(0, 0, 0, 0, Targets.Select(t => (t, 0.0, 0.0)).ToList());
        }

        return new Metrics(
            rows.Count,
            (double)rows.Count(r => r.Prediction.HasAnswer) / rows.Count,
            (double)rows.Count(r => r.Prediction.Top == r.Truth) / rows.Count,
            (double)rows.Count(r => r.Prediction.InTop(r.Truth, 3)) / rows.Count,
            Targets
                .Select(t =>
                    BestThreshold(rows, t) is { } best
                        ? (t, best.Coverage, (double)best.Threshold)
                        : (t, 0.0, 0.0)
                )
                .ToList()
        );
    }
}

internal sealed record MlResource(
    string Variant,
    double TrainSeconds,
    double PeakWorkingSetDeltaMb,
    double AllocatedMb,
    double ModelFileMb,
    double ResidentModelMb,
    double PageScoreMs
);

internal sealed record NeighborResource(
    string Variant,
    double BuildSeconds,
    double IndexHeapMb,
    double PageScoreMs
);

internal sealed record ResourceResult(
    int TrainRows,
    int Classes,
    int Counterparties,
    double BaselineWorkingSetMb,
    IReadOnlyList<MlResource> Ml,
    IReadOnlyList<NeighborResource> Neighbors
);

internal static class ResourceProbe
{
    private const int PageSize = 50;

    public static ResourceResult Run(IReadOnlyList<Example> rows, EvalOptions options)
    {
        Console.Error.WriteLine("Measuring resources");
        var page = rows.TakeLast(PageSize).ToList();
        var train = rows.SkipLast(PageSize).ToList();

        Compact();
        var baselineWorkingSet = Environment.WorkingSet;
        var ml = new[] { FeatureSet.Text, FeatureSet.All }
            .Select(f => MeasureMl(new MlNetEngine(f, options.Threads), f, train, page))
            .ToList();
        var neighbors = new[]
        {
            (FeatureSet.Text, Target.Account),
            (FeatureSet.Text | FeatureSet.CounterSide, Target.Counterparty),
        }
            .Select(v => MeasureNeighbors(v.Item1, v.Item2, train, page))
            .ToList();

        return new ResourceResult(
            train.Count,
            train.Select(r => r.Label).Distinct().Count(),
            train.Select(r => r.CounterpartyLabel).Distinct().Count(),
            baselineWorkingSet / 1048576.0,
            ml,
            neighbors
        );
    }

    private static void Compact()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
    }

    private static MlResource MeasureMl(
        MlNetEngine engine,
        FeatureSet features,
        List<Example> train,
        List<Example> page
    )
    {
        Compact();
        var before = Environment.WorkingSet;
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var peak = before;
        using var sampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                peak = Math.Max(peak, Environment.WorkingSet);
                await Task.Delay(20, CancellationToken.None);
            }
        });

        var stopwatch = Stopwatch.StartNew();
        var (context, model) = engine.Train(train, Target.Account);
        stopwatch.Stop();
        sampling.Cancel();
        sampler.Wait();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        var schema = context.Data.LoadFromEnumerable(new[] { new MlInput() }).Schema;
        using var file = new MemoryStream();
        context.Model.Save(model, schema, file);
        var fileBytes = file.Length;
        model = null;

        Compact();
        var beforeLoad = GC.GetTotalMemory(forceFullCollection: true);
        file.Position = 0;
        var loadContext = new MLContext(seed: 0);
        var loaded = loadContext.Model.Load(file, out _);
        using var predictionEngine = loadContext.Model.CreatePredictionEngine<MlInput, MlOutput>(
            loaded
        );
        predictionEngine.Predict(MlInput.From(page[0], Target.Account));
        var resident = GC.GetTotalMemory(forceFullCollection: true) - beforeLoad;

        var scoring = Stopwatch.StartNew();
        foreach (var row in page)
        {
            predictionEngine.Predict(MlInput.From(row, Target.Account));
        }

        scoring.Stop();
        GC.KeepAlive(loaded);

        return new MlResource(
            features.Describe(),
            stopwatch.Elapsed.TotalSeconds,
            (peak - before) / 1048576.0,
            allocated / 1048576.0,
            fileBytes / 1048576.0,
            resident / 1048576.0,
            scoring.Elapsed.TotalMilliseconds
        );
    }

    private static NeighborResource MeasureNeighbors(
        FeatureSet features,
        Target target,
        List<Example> train,
        List<Example> page
    )
    {
        var engine = new NearestNeighborEngine(features);
        Compact();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var build = Stopwatch.StartNew();
        var index = engine.Build(train, target);
        build.Stop();
        var heap = GC.GetTotalMemory(forceFullCollection: true) - before;
        engine.Predict(index, [page[0]]);
        var scoring = Stopwatch.StartNew();
        engine.Predict(index, page);
        scoring.Stop();
        GC.KeepAlive(index);
        return new NeighborResource(
            $"{features.Describe()} ({target})",
            build.Elapsed.TotalSeconds,
            heap / 1048576.0,
            scoring.Elapsed.TotalMilliseconds
        );
    }
}

internal static class Verbose
{
    public static void Write(string path, IEnumerable<EngineResult> results)
    {
        var builder = new StringBuilder("engine,task,date,truth,predicted,confidence,row\n");
        foreach (var result in results.Where(r => r.Engine != "Baseline"))
        {
            foreach (var row in result.Rows.Where(r => r.Prediction.Top != r.Truth))
            {
                builder.AppendLine(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Csv(result.Engine)},{result.Target},{row.Row.Date:yyyy-MM-dd},{Csv(row.Truth)},{Csv(row.Prediction.Top ?? "")},{row.Prediction.Confidence:0.000},{Csv(row.Row.RawDescription)}"
                    )
                );
            }
        }

        File.WriteAllText(path, builder.ToString());
    }

    private static string Csv(string value) =>
        $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}

internal sealed class Report
{
    private readonly StringBuilder _builder = new();

    public void Line(string text = "") => _builder.AppendLine(text);

    private void Row(params object[] cells) =>
        Line(
            "| "
                + string.Join(
                    " | ",
                    cells.Select(c => Convert.ToString(c, CultureInfo.InvariantCulture))
                )
                + " |"
        );

    private void Header(params string[] cells)
    {
        Row(cells);
        Row(cells.Select(_ => (object)"---").ToArray());
    }

    private static string Pct(double value) =>
        string.Create(CultureInfo.InvariantCulture, $"{value * 100:0.0}%");

    private static string Num(double value, string format = "0.0") =>
        value.ToString(format, CultureInfo.InvariantCulture);

    public void Profile(DataProfile p, EvalOptions options)
    {
        Line("# Suggestion engine evaluation");
        Line();
        Line(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC on {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} cores), {options.Provider}, trainer threads {options.Threads}."
            )
        );
        Line();
        Line("## Data");
        Line();
        Header("Metric", "Value");
        Row("Bank transactions", p.BankTransactions);
        Row("In Inbox", p.Inbox);
        Row("Dismissed", p.Dismissed);
        Row("Entry shared by several bank transactions", p.SharedEntry);
        Row("Self-transfers", p.SelfTransfer);
        Row("Loan-managed", p.LoanManaged);
        Row("Splits", p.Split);
        Row("Unusable", p.Unusable);
        Row("**Labeled examples**", p.Labeled);
        Row("Accounts used as labels", p.LabelAccounts);
        Row("Postable accounts", p.PostableAccounts);
        Row("Counterparties used as labels", p.Counterparties);
        Row("Date range", $"{p.From:yyyy-MM-dd} to {p.To:yyyy-MM-dd}");
        Row("With mandate ID", p.WithMandate);
        Row("With creditor ID", p.WithCreditor);
        Row("With Counter-side BankAccount", p.WithCounterSide);
        Row("On a card", p.Card);
        Line();
    }

    public void Resources(ResourceResult r)
    {
        Line("## Resources (full history)");
        Line();
        Line(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{r.TrainRows} training rows, {r.Classes} Accounts, {r.Counterparties} Counterparties. Process working set before training: {Num(r.BaselineWorkingSetMb)} MB."
            )
        );
        Line();
        Header(
            "ML.NET Account model",
            "Train",
            "Peak WS increase",
            "Allocated",
            "Model file",
            "Loaded model",
            "Score 50 rows"
        );
        foreach (var m in r.Ml)
        {
            Row(
                m.Variant,
                $"{Num(m.TrainSeconds, "0.00")} s",
                $"{Num(m.PeakWorkingSetDeltaMb)} MB",
                $"{Num(m.AllocatedMb)} MB",
                $"{Num(m.ModelFileMb, "0.00")} MB",
                $"{Num(m.ResidentModelMb)} MB",
                $"{Num(m.PageScoreMs)} ms"
            );
        }

        Line();
        Header("Nearest neighbors index", "Build", "Index size", "Score 50 rows");
        foreach (var n in r.Neighbors)
        {
            Row(
                n.Variant,
                $"{Num(n.BuildSeconds, "0.00")} s",
                $"{Num(n.IndexHeapMb)} MB",
                $"{Num(n.PageScoreMs)} ms"
            );
        }

        Line();
    }

    public void ReplayResults(List<EngineResult> results, string description)
    {
        Line("## Replay");
        Line();
        Line($"{description}. Monthly retrain; the baseline is live.");
        foreach (var task in new[] { Target.Account, Target.Counterparty })
        {
            Line();
            Line($"### {task}");
            Line();
            Header("Engine", "Subset", "Rows", "Top-1", "Top-3", "Cov@90%", "Cov@95%", "Cov@98%");
            foreach (var result in results.Where(r => r.Target == task))
            {
                foreach (var (subset, rows) in Subsets(result.Rows))
                {
                    var m = Metrics.Of(rows);
                    Row(
                        result.Engine,
                        subset,
                        m.Total,
                        Pct(m.Top1),
                        Pct(m.Top3),
                        Pct(m.Coverage[0].Coverage),
                        Pct(m.Coverage[1].Coverage),
                        Pct(m.Coverage[2].Coverage)
                    );
                }
            }
        }

        Line();
        Line(
            "Cov@X% is the share of all rows that could be pre-filled while keeping precision at or above X%, with a cutoff chosen in hindsight."
        );
        Line();
    }

    private static IEnumerable<(string, List<Scored>)> Subsets(IReadOnlyList<Scored> rows)
    {
        yield return ("all", rows.ToList());
        yield return ("card", rows.Where(r => r.Row.IsCard).ToList());
        yield return ("no counter-side", rows.Where(r => !r.Row.HasCounterSide).ToList());
        yield return ("processor-like", rows.Where(r => r.Row.IsProcessorLike).ToList());
        yield return ("novel text", rows.Where(r => r.Novel).ToList());
    }

    public void Tuning(
        List<TuningResult> account,
        List<TuningResult> counterparty,
        string description
    )
    {
        Line("## Nearest-neighbor tuning");
        Line();
        Line(
            $"Grid search on {description}. Ranked by hindsight coverage at 95% precision; the winner is evaluated below on the later window."
        );
        foreach (var results in new[] { account, counterparty })
        {
            Line();
            Line($"### {results[0].Target} ({results[0].Features.Describe()})");
            Line();
            Header("Rank", "Tokens", "Vote", "Top-1", "Top-3", "Cov@90%", "Cov@95%", "Cov@98%");
            var defaultRank = results.FindIndex(r =>
                r.Tokens == TokenSettings.Default && r.Vote == VoteSettings.Default
            );
            foreach (
                var (result, rank) in results
                    .Select((r, i) => (r, i))
                    .Where(x => x.i < 10 || x.i == defaultRank)
            )
            {
                Row(
                    rank == defaultRank ? $"{rank + 1} (default)" : $"{rank + 1}",
                    result.Tokens,
                    result.Vote,
                    Pct(result.Metrics.Top1),
                    Pct(result.Metrics.Top3),
                    Pct(result.Metrics.Coverage[0].Coverage),
                    Pct(result.Metrics.Coverage[1].Coverage),
                    Pct(result.Metrics.Coverage[2].Coverage)
                );
            }
        }

        Line();
    }

    public void Calibration(List<CalibrationResult> calibrations, IReadOnlyList<string> detailed)
    {
        Line("## Per-install calibration");
        Line();
        Line(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Before each month, the cutoff is chosen to reach the holdout precision on the previous N months (model trained on everything older), then applied to that month. Months with fewer than {Replay.MinimumHoldoutRows} holdout rows pre-fill nothing. Months below 95% counts months whose pre-filled rows missed 95% precision."
            )
        );
        Line();
        Header(
            "Engine",
            "Target",
            "Holdout",
            "Holdout precision",
            "Realized precision",
            "Realized coverage",
            "Hindsight cov@95%",
            "Months below 95%",
            "Months without pre-fill"
        );
        foreach (var c in calibrations)
        {
            var (precision, coverage) = Realized(c);
            Row(
                c.Engine,
                c.Target,
                $"{c.HoldoutMonths} months",
                Pct(c.HoldoutPrecision),
                precision is { } p ? Pct(p) : "-",
                Pct(coverage),
                Pct(c.OracleCoverage),
                c.Months.Count(m =>
                    m.Prefilled > 0 && m.PrefilledCorrect < Replay.ReportedPrecision * m.Prefilled
                ),
                c.Months.Count(m => m.Threshold is null)
            );
        }

        foreach (var name in detailed)
        {
            var best = calibrations
                .Where(c => c.Engine == name)
                .Select(c => (Calibration: c, Realized: Realized(c)))
                .OrderByDescending(c => c.Realized.Precision >= Replay.ReportedPrecision)
                .ThenByDescending(c => c.Realized.Coverage)
                .Select(c => c.Calibration)
                .FirstOrDefault();
            if (best is null)
            {
                continue;
            }

            Line();
            Line(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"### {best.Engine} / {best.Target}, {best.HoldoutMonths} months at {best.HoldoutPrecision * 100:0}%"
                )
            );
            Line();
            Header("Month", "Holdout rows", "Cutoff", "Rows", "Pre-filled", "Precision");
            foreach (var m in best.Months)
            {
                Row(
                    m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    m.HoldoutRows,
                    m.Threshold is { } t ? Num(t, "0.000") : "-",
                    m.TestRows,
                    m.Prefilled,
                    m.Prefilled == 0 ? "-" : Pct((double)m.PrefilledCorrect / m.Prefilled)
                );
            }
        }

        Line();
    }

    private static (double? Precision, double Coverage) Realized(CalibrationResult c)
    {
        var prefilled = c.Months.Sum(m => m.Prefilled);
        var correct = c.Months.Sum(m => m.PrefilledCorrect);
        var tests = c.Months.Sum(m => m.TestRows);
        return (
            prefilled == 0 ? null : (double)correct / prefilled,
            tests == 0 ? 0 : (double)prefilled / tests
        );
    }

    public void PerAccount(List<EngineResult> accountResults)
    {
        Line("## Top-1 recall per Account (by Code)");
        Line();
        Header(["Code", "Rows", .. accountResults.Select(r => r.Engine)]);
        foreach (
            var group in accountResults[0]
                .Rows.GroupBy(r => r.Truth)
                .OrderByDescending(g => g.Count())
        )
        {
            Row([
                group.Key,
                group.Count(),
                .. accountResults.Select(r =>
                    Pct(
                        (double)
                            r.Rows.Count(s => s.Truth == group.Key && s.Prediction.Top == s.Truth)
                            / group.Count()
                    )
                ),
            ]);
        }

        Line();
    }

    public void Write(EvalOptions options)
    {
        var text = _builder.ToString();
        if (options.OutPath is { } path)
        {
            File.WriteAllText(path, text);
            Console.Error.WriteLine($"Report written to {path}");
        }

        Console.Out.Write(text);
    }
}
