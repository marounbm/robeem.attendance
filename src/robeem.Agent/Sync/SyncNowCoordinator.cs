using System.Globalization;
using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Does what a person asked for by pressing <i>Sync now</i> on the Agents screen: reads every machine and folder at once, sends what was
/// found, and writes what happened to the log. The request reaches the agent with its configuration (the agent only calls out), is run
/// once whatever the number of calls that repeat it, and ends with a report that the next heartbeat carries to the server.
/// </summary>
public sealed class SyncNowCoordinator
{
    private static readonly TimeSpan DefaultDrainTimeout = TimeSpan.FromSeconds(60);

    private readonly TimeSpan _drainTimeout;
    private readonly AgentRuntime _runtime;
    private readonly DevicePoller _devices;
    private readonly FolderPoller _folders;
    private readonly Outbox _outbox;
    private readonly OutboxSignal _outboxSignal;
    private readonly HeartbeatSignal _heartbeat;
    private readonly ILogger<SyncNowCoordinator> _logger;
    private readonly object _gate = new();

    public SyncNowCoordinator(
        AgentRuntime runtime,
        DevicePoller devices,
        FolderPoller folders,
        Outbox outbox,
        OutboxSignal outboxSignal,
        HeartbeatSignal heartbeat,
        ILogger<SyncNowCoordinator> logger,
        TimeSpan? drainTimeout = null)
    {
        _drainTimeout = drainTimeout ?? DefaultDrainTimeout;
        _runtime = runtime;
        _devices = devices;
        _folders = folders;
        _outbox = outbox;
        _outboxSignal = outboxSignal;
        _heartbeat = heartbeat;
        _logger = logger;
    }

    /// <summary>Gets the sync that is running, or null; a test waits for it.</summary>
    public Task? Running { get; private set; }

    /// <summary>
    /// Takes up the request the server's configuration carries, once. Returns at once: the sync runs on its own, so the heartbeat that
    /// brought the request is not held up by it.
    /// </summary>
    public void Observe(AgentSyncRequest? request, CancellationToken cancellationToken)
    {
        // The server has no such request waiting any more: it has the report, which can be forgotten.
        _runtime.SyncReportAcknowledged(request);
        if (request is null)
        {
            return;
        }

        lock (_gate)
        {
            if (request.Id <= _runtime.SyncHandledId || Running is { IsCompleted: false })
            {
                return;
            }

            _runtime.SyncStarted(request.Id);
            Running = Task.Run(() => RunAsync(request, cancellationToken), CancellationToken.None);
        }
    }

    /// <summary>Runs one sync now: read, send, and report. Public so the tests can drive it without the heartbeat.</summary>
    public async Task RunAsync(AgentSyncRequest request, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Sync now requested from the server by {By} (request {RequestId}, asked {At}). Reading the machines and folders.",
            request.RequestedBy.Length > 0 ? request.RequestedBy : "an administrator",
            request.Id,
            request.RequestedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        RoundResult result;
        int waiting;
        try
        {
            result = await _devices.RunRoundAsync(cancellationToken) + await _folders.RunRoundAsync(cancellationToken);

            // What was read is in the outbox: have it sent now, and wait (a while at most) until it has gone.
            _outboxSignal.Set();
            waiting = await WaitForOutboxAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The agent is stopping. The report is kept and sent when it is back, so the request does not wait for ever; asking again is the person's.
            _logger.LogWarning("Sync now {RequestId} was interrupted because the agent is stopping.", request.Id);
            _runtime.SyncFinished(new AgentSyncReport { RequestId = request.Id, CompletedAt = DateTimeOffset.Now, Summary = "Interrupted: the agent was stopped before it finished." });
            return;
        }

        var summary = Summary(result, waiting);
        if (result.Failed > 0 || waiting > 0)
        {
            _logger.LogWarning("Sync now {RequestId} finished with problems: {Summary}", request.Id, summary);
        }
        else
        {
            _logger.LogInformation("Sync now {RequestId} finished: {Summary}", request.Id, summary);
        }

        _runtime.SyncFinished(new AgentSyncReport { RequestId = request.Id, CompletedAt = DateTimeOffset.Now, Summary = summary });

        // The next round of each loop starts counting from now, and the server hears of it at once.
        _devices.Reschedule();
        _folders.Reschedule();
        _heartbeat.Wake();
    }

    // Names counts only: never a file name, an employee or the token.
    internal static string Summary(RoundResult result, int punchesWaiting)
    {
        static string Plural(int count, string one, string many) => $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";

        var text = $"Looked at {Plural(result.Sources, "machine or folder", "machines and folders")}: took {Plural(result.Punches, "punch", "punches")}";
        if (result.Files > 0)
        {
            text += $" from {Plural(result.Files, "file", "files")}";
        }

        text += $"; {Plural(punchesWaiting, "punch is", "punches are")} still waiting to be sent";
        if (result.Failed > 0)
        {
            text += $"; {Plural(result.Failed, "source", "sources")} could not be read or reached";
        }

        return text + ".";
    }

    private async Task<int> WaitForOutboxAsync(CancellationToken cancellationToken)
    {
        var until = DateTimeOffset.UtcNow + _drainTimeout;
        while (_outbox.Waiting(null, 1, 1).Total > 0 && DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }

        return _outbox.Waiting(null, 1, 1).Total;
    }
}
