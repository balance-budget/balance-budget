namespace Balance.Services.Suggestions;

/// <summary>Asks for the <see cref="SuggestionIndex"/> to be rebuilt.</summary>
internal interface ISuggestionIndexRebuildTrigger
{
    Task RequestAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Rebuilds within the calling request. Used where the job scheduler does not run (integration
/// tests, design time); the running app replaces it with the Quartz-backed trigger.
/// </summary>
internal sealed class InlineSuggestionIndexRebuildTrigger : ISuggestionIndexRebuildTrigger
{
    private readonly SuggestionIndexBuilder _builder;

    public InlineSuggestionIndexRebuildTrigger(SuggestionIndexBuilder builder)
    {
        _builder = builder;
    }

    public Task RequestAsync(CancellationToken cancellationToken) =>
        _builder.RebuildIfStaleAsync(cancellationToken);
}
