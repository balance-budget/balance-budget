using System.Diagnostics;
using Balance.Data;
using Balance.Services.Logging;
using Microsoft.Extensions.Logging;

namespace Balance.Services.Suggestions;

/// <summary>Rebuilds the <see cref="SuggestionIndex"/> when the training set has changed.</summary>
internal sealed class SuggestionIndexBuilder
{
    private readonly BalanceDbContext _dbContext;
    private readonly SuggestionIndexHolder _holder;
    private readonly ILogger<SuggestionIndexBuilder> _logger;

    public SuggestionIndexBuilder(
        BalanceDbContext dbContext,
        SuggestionIndexHolder holder,
        ILogger<SuggestionIndexBuilder> logger
    )
    {
        _dbContext = dbContext;
        _holder = holder;
        _logger = logger;
    }

    public async Task RebuildIfStaleAsync(CancellationToken cancellationToken)
    {
        var fingerprint = await SuggestionFingerprint.ComputeAsync(_dbContext, cancellationToken);
        if (_holder.Current?.Fingerprint == fingerprint)
            return;

        var stopwatch = Stopwatch.StartNew();
        var examples = await SuggestionTrainingSet.LoadAsync(_dbContext, cancellationToken);
        var index = SuggestionIndex.Build(examples, fingerprint);
        _holder.Swap(index);
        _logger.SuggestionIndexRebuilt(
            index.RowCount,
            index.AccountCutoff,
            index.CounterpartyCutoff,
            stopwatch.ElapsedMilliseconds
        );
    }
}
