using robeem.Agent.Cloud;
using robeem.Agent.Storage;

namespace robeem.Agent.Sync;

/// <summary>
/// Sends what the poller queued, oldest first. A batch is deleted only when the server has confirmed it. When the server can't be
/// reached the batches wait, and the sender tries again with a growing pause.
/// </summary>
public sealed class OutboxSender : BackgroundService
{
    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    private readonly Outbox _outbox;
    private readonly OutboxSignal _signal;
    private readonly CloudClient _cloud;
    private readonly AgentStateStore _state;
    private readonly AgentRuntime _runtime;
    private readonly ILogger<OutboxSender> _logger;

    public OutboxSender(Outbox outbox, OutboxSignal signal, CloudClient cloud, AgentStateStore state, AgentRuntime runtime, ILogger<OutboxSender> logger)
    {
        _outbox = outbox;
        _signal = signal;
        _cloud = cloud;
        _state = state;
        _runtime = runtime;
        _logger = logger;
    }

    /// <summary>Sends every queued batch it can. False when one has to wait for a later try.</summary>
    public async Task<bool> DrainAsync(CancellationToken cancellationToken)
    {
        while (_outbox.Peek() is { } entry)
        {
            switch (await _cloud.SendPunchesAsync(entry.Batch, cancellationToken))
            {
                case PunchDelivery.Delivered:
                    _outbox.Complete(entry);
                    _state.Update(entry.Batch.DeviceId, s => s.TotalDelivered += entry.Batch.Punches.Count);
                    _runtime.Reached();
                    break;

                case PunchDelivery.Refused:
                    _logger.LogError("The server refused a batch of {Count} punches for device {Device}: {Problem} It was set aside in the rejected folder.", entry.Batch.Punches.Count, entry.Batch.DeviceId, _cloud.LastProblem);
                    _outbox.Reject(entry);
                    break;

                default:
                    _runtime.Unreachable(_cloud.LastProblem);
                    _logger.LogWarning("Punches are waiting: {Problem}", _cloud.LastProblem);
                    return false;
            }
        }

        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause = TimeSpan.FromSeconds(5);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var allSent = await DrainAsync(stoppingToken);
                pause = allSent ? TimeSpan.FromSeconds(5) : TimeSpan.FromTicks(Math.Min(LongestPause.Ticks, pause.Ticks * 2));
                await _signal.WaitAsync(allSent ? IdleWait : pause, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The queue's disk is busy or briefly refused a file: the sender must not die of it, or nothing would ever be sent again.
                _logger.LogWarning("The queue could not be read or changed ({Message}). Trying again shortly.", ex.Message);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
