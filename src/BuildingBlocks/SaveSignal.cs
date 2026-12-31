namespace BuildingBlocks;

/// <summary>Says that something was saved: a command committed, or an event was handled. The notification check waits on it, so that
/// what a save made is told within a minute. Any number of saves before it looks is one wake-up.
/// <para>Like <c>OutboxSignal</c>, an optimization and not the guarantee: a job that saves by itself says nothing, and neither does another
/// process. The check also runs by the clock.</para></summary>
public sealed class SaveSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    /// <summary>Call after the commit, never before.</summary>
    public void Nudge()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A wake-up is already pending.
        }
    }

    /// <summary>Waits for the next save, or <paramref name="fallback"/>, whichever comes first.</summary>
    public Task WaitAsync(TimeSpan fallback, CancellationToken ct) => _signal.WaitAsync(fallback, ct);
}
