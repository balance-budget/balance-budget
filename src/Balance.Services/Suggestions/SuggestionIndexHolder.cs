namespace Balance.Services.Suggestions;

/// <summary>
/// Holds the current <see cref="SuggestionIndex"/> for the whole app. A rebuild swaps in a new
/// index whole, so readers always see one consistent index and never wait for a rebuild.
/// </summary>
internal sealed class SuggestionIndexHolder
{
    private SuggestionIndex? _current;
    private int _rebuildPending;

    public SuggestionIndex? Current => Volatile.Read(ref _current);

    public void Swap(SuggestionIndex index) => Volatile.Write(ref _current, index);

    /// <summary>Claims the pending rebuild; false when one is already queued or running.</summary>
    public bool TryMarkRebuildPending() => Interlocked.Exchange(ref _rebuildPending, 1) == 0;

    public void ClearRebuildPending() => Volatile.Write(ref _rebuildPending, 0);
}
