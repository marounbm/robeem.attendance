namespace robeem.Agent.Sync;

/// <summary>Wakes a loop that is waiting out a pause, so that it does not have to wait for the pause to end.</summary>
public class WakeSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signalled: the loop will look.
        }
    }

    /// <summary>Waits for <see cref="Wake"/> for at most <paramref name="timeout"/>; true when it was woken, false when the time ran out.</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _signal.WaitAsync(timeout, cancellationToken);
}
