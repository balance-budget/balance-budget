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
// mimic a small NAS), --skip-ablation, --skip-curve, --out <report.md>, --verbose <misses.csv>.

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
var replay = new Replay(examples.Rows, options);
var results = replay.Run(FeatureSet.All, includeBaseline: true, includeHybrid: true);
report.ReplayResults(results, replay.Description);
report.PerAccount(results);

if (!options.SkipAblation)
{
    report.Ablation(replay.RunAblation());
}

if (!options.SkipCurve)
{
    report.LearningCurve(LearningCurve.Run(examples.Rows, options));
}

report.Resources(resources);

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
    public bool SkipAblation { get; private set; }
    public bool SkipCurve { get; private set; }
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
                case "--skip-ablation":
                    options.SkipAblation = true;
                    break;
                case "--skip-curve":
                    options.SkipCurve = true;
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
    All = Text | Keys | OwnAccount | Amount | Day | Metadata,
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

/// <summary>
/// No machine learning: TF-IDF cosine similarity over text tokens, character 4-grams and the
/// exact key tokens, then a similarity-weighted vote among the nearest neighbors.
/// </summary>
internal sealed class NearestNeighborEngine : IEngine
{
    private const int Neighbors = 15;
    private readonly FeatureSet _features;

    public NearestNeighborEngine(FeatureSet features)
    {
        _features = features;
    }

    public string Name => "Nearest neighbors";

    public IReadOnlyList<Prediction> TrainAndPredict(
        IReadOnlyList<Example> train,
        IReadOnlyList<Example> test,
        Target task
    )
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

        double Idf(string token) =>
            Math.Log((train.Count + 1.0) / (documentFrequency.GetValueOrDefault(token) + 1.0))
            + 1.0;

        var postings = new Dictionary<string, List<(int Doc, double Weight)>>(
            StringComparer.Ordinal
        );
        for (var doc = 0; doc < trainTokens.Count; doc++)
        {
            foreach (var (token, weight) in Vector(trainTokens[doc], Idf))
            {
                if (!postings.TryGetValue(token, out var list))
                {
                    postings[token] = list = [];
                }

                list.Add((doc, weight));
            }
        }

        var labels = train.Select(r => task.LabelOf(r)).ToArray();
        var predictions = new List<Prediction>(test.Count);
        var scores = new double[train.Count];
        var touched = new List<int>();
        foreach (var row in test)
        {
            foreach (var (token, weight) in Vector(Tokens(row), Idf))
            {
                if (!postings.TryGetValue(token, out var list))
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
                .Select(doc => (Doc: doc, Similarity: scores[doc]))
                .OrderByDescending(n => n.Similarity)
                .Take(Neighbors)
                .ToList();
            foreach (var doc in touched)
            {
                scores[doc] = 0;
            }

            touched.Clear();
            if (nearest.Count == 0)
            {
                predictions.Add(Prediction.Empty);
                continue;
            }

            var votes = nearest
                .GroupBy(n => labels[n.Doc])
                .Select(g => (Label: g.Key, Weight: g.Sum(n => n.Similarity * n.Similarity)))
                .ToList();
            var total = votes.Sum(v => v.Weight);
            var topSimilarity = nearest[0].Similarity;
            predictions.Add(
                Prediction.FromScores(
                    votes.Select(v => (v.Label, (float)(v.Weight / total * topSimilarity)))
                )
            );
        }

        return predictions;
    }

    private Dictionary<string, double> Tokens(Example row)
    {
        var tokens = new Dictionary<string, double>(StringComparer.Ordinal);
        if (_features.HasFlag(FeatureSet.Text))
        {
            foreach (var word in row.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                tokens[$"w:{word}"] = 1.0;
                var padded = $"_{word}_";
                for (var i = 0; i + 4 <= padded.Length; i++)
                {
                    tokens[$"c:{padded.Substring(i, 4)}"] = 0.5;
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
        AddKey(FeatureSet.Keys, "counterside", row.CounterSide);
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

    public string Name => "ML.NET SDCA";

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
            categorical.AddRange([
                nameof(MlInput.Mandate),
                nameof(MlInput.Creditor),
                nameof(MlInput.CounterSide),
            ]);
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

internal static class Hybrid
{
    /// <summary>Averages the Nearest neighbors and ML.NET score distributions.</summary>
    public static Prediction Blend(Prediction neighbors, Prediction ml) =>
        Prediction.FromScores(
            neighbors
                .Ranked.Concat(ml.Ranked)
                .GroupBy(r => r.Label)
                .Select(g => (g.Key, g.Sum(r => r.Score) / 2))
        );
}

/// <summary>One scored test row.</summary>
internal sealed record Scored(Example Row, Prediction Prediction, string Truth, bool Novel);

internal sealed record EngineResult(string Engine, Target Target, IReadOnlyList<Scored> Rows);

/// <summary>
/// Time-ordered replay: for each of the last N months, train on everything before the month and
/// predict the month. Mirrors a model retrained between monthly import sessions.
/// </summary>
internal sealed class Replay
{
    private readonly IReadOnlyList<Example> _rows;
    private readonly EvalOptions _options;
    private readonly List<(DateOnly Start, List<Example> Train, List<Example> Test)> _folds;

    public Replay(IReadOnlyList<Example> rows, EvalOptions options)
    {
        _rows = rows;
        _options = options;
        var last = rows[^1].Date;
        var firstMonth = new DateOnly(last.Year, last.Month, 1).AddMonths(-(options.Months - 1));
        _folds = [];
        for (var month = firstMonth; month <= last; month = month.AddMonths(1))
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

    public string Description =>
        _folds.Count == 0
            ? "no folds"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{_folds.Count} monthly folds, {_folds[0].Start:yyyy-MM} to {_folds[^1].Start:yyyy-MM}, {_folds.Sum(f => f.Test.Count)} test rows"
            );

    public List<EngineResult> Run(FeatureSet features, bool includeBaseline, bool includeHybrid)
    {
        var results = new List<EngineResult>();
        foreach (var task in new[] { Target.Account, Target.Counterparty })
        {
            var neighbors = RunEngine(new NearestNeighborEngine(features), task);
            var ml = RunEngine(new MlNetEngine(features, _options.Threads), task);
            if (includeBaseline)
            {
                results.Add(RunEngine(new BaselineEngine(), task));
            }

            results.Add(neighbors);
            results.Add(ml);
            if (includeHybrid)
            {
                results.Add(
                    new EngineResult(
                        "Hybrid",
                        task,
                        neighbors
                            .Rows.Zip(ml.Rows)
                            .Select(p =>
                                p.First with
                                {
                                    Prediction = Hybrid.Blend(
                                        p.First.Prediction,
                                        p.Second.Prediction
                                    ),
                                }
                            )
                            .ToList()
                    )
                );
            }
        }

        return results;
    }

    public List<(string Variant, EngineResult Neighbors, EngineResult Ml)> RunAblation()
    {
        var variants = new List<(string, FeatureSet)>
        {
            ("All features", FeatureSet.All),
            ("Text only", FeatureSet.Text),
            ("Without text", FeatureSet.All & ~FeatureSet.Text),
            ("Without keys", FeatureSet.All & ~FeatureSet.Keys),
            ("Without own account", FeatureSet.All & ~FeatureSet.OwnAccount),
            ("Without amount", FeatureSet.All & ~FeatureSet.Amount),
            ("Without day", FeatureSet.All & ~FeatureSet.Day),
            ("Without metadata", FeatureSet.All & ~FeatureSet.Metadata),
        };
        return variants
            .Select(v =>
                (
                    v.Item1,
                    RunEngine(new NearestNeighborEngine(v.Item2), Target.Account),
                    RunEngine(new MlNetEngine(v.Item2, _options.Threads), Target.Account)
                )
            )
            .ToList();
    }

    private EngineResult RunEngine(IEngine engine, Target task)
    {
        var scored = new List<Scored>();
        foreach (var (start, train, test) in _folds)
        {
            Console.Error.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{engine.Name} / {task}: fold {start:yyyy-MM} ({train.Count} train, {test.Count} test)"
                )
            );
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

    public static Metrics Of(IReadOnlyList<Scored> rows)
    {
        if (rows.Count == 0)
        {
            return new Metrics(0, 0, 0, 0, Targets.Select(t => (t, 0.0, 0.0)).ToList());
        }

        var total = rows.Count;
        var answered = rows.Where(r => r.Prediction.HasAnswer).ToList();
        var ordered = answered.OrderByDescending(r => r.Prediction.Confidence).ToList();
        var coverage = new List<(double, double, double)>();
        foreach (var target in Targets)
        {
            int correct = 0,
                best = 0;
            var threshold = 0.0;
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

            coverage.Add((target, (double)best / total, threshold));
        }

        return new Metrics(
            total,
            (double)answered.Count / total,
            (double)rows.Count(r => r.Prediction.Top == r.Truth) / total,
            (double)rows.Count(r => r.Prediction.InTop(r.Truth, 3)) / total,
            coverage
        );
    }
}

internal static class LearningCurve
{
    private const int TestSize = 500;

    public static List<(int TrainSize, Metrics Baseline, Metrics Neighbors, Metrics Ml)> Run(
        IReadOnlyList<Example> rows,
        EvalOptions options
    )
    {
        var results = new List<(int, Metrics, Metrics, Metrics)>();
        foreach (var size in new[] { 50, 100, 200, 500, 1000, 2000, 5000, 10000 })
        {
            if (size + TestSize > rows.Count)
            {
                break;
            }

            Console.Error.WriteLine(
                string.Create(CultureInfo.InvariantCulture, $"Learning curve: {size} rows")
            );
            var train = rows.Take(size).ToList();
            var test = rows.Skip(size).Take(TestSize).ToList();
            var seen = train.Select(r => r.TextKey).ToHashSet(StringComparer.Ordinal);
            Metrics Score(IEngine engine)
            {
                var predictions = engine.TrainAndPredict(train, test, Target.Account);
                return Metrics.Of(
                    test.Select(
                            (r, i) =>
                                new Scored(r, predictions[i], r.Label, !seen.Contains(r.TextKey))
                        )
                        .ToList()
                );
            }

            results.Add(
                (
                    size,
                    Score(new BaselineEngine()),
                    Score(new NearestNeighborEngine(FeatureSet.All)),
                    Score(new MlNetEngine(FeatureSet.All, options.Threads))
                )
            );
        }

        return results;
    }
}

internal sealed record ResourceResult(
    int TrainRows,
    int Classes,
    double TrainSeconds,
    double BaselineWorkingSetMb,
    double PeakWorkingSetDeltaMb,
    double AllocatedMb,
    double ModelFileMb,
    double ResidentModelMb,
    double PageScoreMs,
    double NeighborsBuildSeconds,
    double NeighborsPageMs
);

internal static class ResourceProbe
{
    private const int PageSize = 50;

    public static ResourceResult Run(IReadOnlyList<Example> rows, EvalOptions options)
    {
        Console.Error.WriteLine("Measuring resources");
        var page = rows.TakeLast(PageSize).ToList();
        var train = rows.SkipLast(PageSize).ToList();
        var engine = new MlNetEngine(FeatureSet.All, options.Threads);

        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        var baselineWorkingSet = Environment.WorkingSet;
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var peak = baselineWorkingSet;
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

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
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

        var neighbors = new NearestNeighborEngine(FeatureSet.All);
        var neighborsTotal = Stopwatch.StartNew();
        neighbors.TrainAndPredict(train, [page[0]], Target.Account);
        neighborsTotal.Stop();
        var neighborsPage = Stopwatch.StartNew();
        neighbors.TrainAndPredict(train, page, Target.Account);
        neighborsPage.Stop();

        return new ResourceResult(
            train.Count,
            train.Select(r => r.Label).Distinct().Count(),
            stopwatch.Elapsed.TotalSeconds,
            baselineWorkingSet / 1048576.0,
            (peak - baselineWorkingSet) / 1048576.0,
            allocated / 1048576.0,
            fileBytes / 1048576.0,
            resident / 1048576.0,
            scoring.Elapsed.TotalMilliseconds,
            neighborsTotal.Elapsed.TotalSeconds,
            Math.Max(0, (neighborsPage.Elapsed - neighborsTotal.Elapsed).TotalMilliseconds)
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
            Header(
                "Engine",
                "Subset",
                "Rows",
                "Answered",
                "Top-1",
                "Top-3",
                "Cov@90%",
                "Cov@95%",
                "Cov@98%",
                "Thr@95%"
            );
            foreach (var result in results.Where(r => r.Target == task))
            {
                foreach (var (subset, rows) in Subsets(result.Rows))
                {
                    var m = Metrics.Of(rows);
                    Row(
                        result.Engine,
                        subset,
                        m.Total,
                        Pct(m.Answered),
                        Pct(m.Top1),
                        Pct(m.Top3),
                        Pct(m.Coverage[0].Coverage),
                        Pct(m.Coverage[1].Coverage),
                        Pct(m.Coverage[2].Coverage),
                        Num(m.Coverage[1].Threshold, "0.000")
                    );
                }
            }
        }

        Line();
        Line(
            "Cov@X% is the share of all rows that could be pre-filled while keeping precision at or above X%."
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

    public void PerAccount(List<EngineResult> results)
    {
        var accountResults = results.Where(r => r.Target == Target.Account).ToList();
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

    public void Ablation(List<(string Variant, EngineResult Neighbors, EngineResult Ml)> ablation)
    {
        Line("## Feature ablation (Account)");
        Line();
        Header("Features", "NN top-1", "NN cov@95%", "ML top-1", "ML cov@95%");
        foreach (var (variant, neighbors, ml) in ablation)
        {
            var n = Metrics.Of(neighbors.Rows);
            var m = Metrics.Of(ml.Rows);
            Row(
                variant,
                Pct(n.Top1),
                Pct(n.Coverage[1].Coverage),
                Pct(m.Top1),
                Pct(m.Coverage[1].Coverage)
            );
        }

        Line();
    }

    public void LearningCurve(
        List<(int TrainSize, Metrics Baseline, Metrics Neighbors, Metrics Ml)> curve
    )
    {
        Line("## Learning curve (Account)");
        Line();
        Line("Train on the first N rows, test on the next 500.");
        Line();
        Header("Train rows", "Baseline top-1", "NN top-1", "NN cov@95%", "ML top-1", "ML cov@95%");
        foreach (var (size, baseline, neighbors, ml) in curve)
        {
            Row(
                size,
                Pct(baseline.Top1),
                Pct(neighbors.Top1),
                Pct(neighbors.Coverage[1].Coverage),
                Pct(ml.Top1),
                Pct(ml.Coverage[1].Coverage)
            );
        }

        Line();
    }

    public void Resources(ResourceResult r)
    {
        Line("## Resources (Account model, full history)");
        Line();
        Header("Metric", "Value");
        Row("Training rows / classes", $"{r.TrainRows} / {r.Classes}");
        Row("ML.NET training time", $"{Num(r.TrainSeconds, "0.00")} s");
        Row("Process working set before training", $"{Num(r.BaselineWorkingSetMb)} MB");
        Row("ML.NET peak working set increase", $"{Num(r.PeakWorkingSetDeltaMb)} MB");
        Row("ML.NET allocated during training", $"{Num(r.AllocatedMb)} MB");
        Row("ML.NET model file", $"{Num(r.ModelFileMb, "0.00")} MB");
        Row("ML.NET loaded model (managed heap)", $"{Num(r.ResidentModelMb)} MB");
        Row("ML.NET score one page of 50", $"{Num(r.PageScoreMs)} ms");
        Row("Nearest neighbors index build", $"{Num(r.NeighborsBuildSeconds, "0.00")} s");
        Row("Nearest neighbors score one page of 50", $"{Num(r.NeighborsPageMs)} ms");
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
