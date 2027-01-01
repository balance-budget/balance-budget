using Balance.Services.Suggestions;
using Quartz;

namespace Balance.Services.Jobs;

/// <summary>
/// Rebuilds the Suggestion index off the request path (ADR-0043). Runs once at startup and
/// whenever an Inbox read finds the index stale; never on a schedule.
/// </summary>
internal sealed class SuggestionIndexJob : IJob
{
    public static readonly JobKey Key = new(nameof(SuggestionIndexJob));

    private readonly SuggestionIndexBuilder _builder;
    private readonly SuggestionIndexHolder _holder;

    public SuggestionIndexJob(SuggestionIndexBuilder builder, SuggestionIndexHolder holder)
    {
        _builder = builder;
        _holder = holder;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken ct)
    {
        try
        {
            await _builder.RebuildIfStaleAsync(ct);
        }
        finally
        {
            _holder.ClearRebuildPending();
        }
    }
}

/// <summary>Queues a <see cref="SuggestionIndexJob"/> run unless one is already pending.</summary>
internal sealed class QuartzSuggestionIndexRebuildTrigger : ISuggestionIndexRebuildTrigger
{
    private readonly ISchedulerFactory _schedulerFactory;
    private readonly SuggestionIndexHolder _holder;

    public QuartzSuggestionIndexRebuildTrigger(
        ISchedulerFactory schedulerFactory,
        SuggestionIndexHolder holder
    )
    {
        _schedulerFactory = schedulerFactory;
        _holder = holder;
    }

    public async Task RequestAsync(CancellationToken cancellationToken)
    {
        if (!_holder.TryMarkRebuildPending())
            return;

        try
        {
            var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
            await scheduler.TriggerJob(SuggestionIndexJob.Key, cancellationToken);
        }
        catch
        {
            _holder.ClearRebuildPending();
            throw;
        }
    }
}
