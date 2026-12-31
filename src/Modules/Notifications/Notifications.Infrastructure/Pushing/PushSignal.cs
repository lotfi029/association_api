namespace Notifications.Infrastructure.Pushing;

/// <summary>Says that a push was saved, so that it is sent at once. Only faster, not the guarantee: <see cref="PushLoop"/> also looks by the
/// clock.</summary>
internal sealed class PushSignal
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

    public Task WaitAsync(TimeSpan fallback, CancellationToken ct) => _signal.WaitAsync(fallback, ct);
}
