using System.Globalization;
using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Does what a person asked for by pressing <i>Sync now</i>: reads every machine and folder at once, sends what was found, and writes what
/// happened to the log. It is pressed on this computer's status page (<see cref="TryStartLocal"/>); a request from an older server still
/// reaches the agent with its configuration (the agent only calls out), is run once whatever the number of calls that repeat it, and ends
/// with a report that the next heartbeat carries to the server.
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

    /// <summary>Gets a value indicating whether a sync is running now, whoever asked for it.</summary>
    public bool IsRunning => Running is { IsCompleted: false };

    /// <summary>Gets what the last <i>Sync now</i> pressed on this computer's status page did, and when; null when none was pressed since the agent started.</summary>
    public AgentSyncReport? LastLocal { get; private set; }

    /// <summary>
    /// Starts a sync because a person pressed <i>Sync now</i> on this computer's status page. Returns at once; false when a sync is already
    /// running (it is not started a second time). It has no request number and no report for the server: only the log and the status page say what it did.
    /// </summary>
    public bool TryStartLocal(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (IsRunning)
            {
                return false;
            }

            Running = Task.Run(() => RunLocalAsync(cancellationToken), CancellationToken.None);
            return true;
        }
    }

    /// <summary>Runs one sync pressed on this computer: read, send, and note what happened. Public so the tests can drive it.</summary>
    public async Task RunLocalAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Sync now pressed on this computer. Reading the machines and folders.");

        string summary;
        try
        {
            if (await ReadAndSendAsync(cancellationToken) is not { } outcome)
            {
                _logger.LogWarning("Sync now pressed on this computer was interrupted because the agent is stopping.");
                LastLocal = new AgentSyncReport { CompletedAt = DateTimeOffset.Now, Summary = "Interrupted: the agent was stopped before it finished." };
                return;
            }

            summary = outcome.Summary;
            if (outcome.HadProblems)
            {
                _logger.LogWarning("Sync now pressed on this computer finished with problems: {Summary}", summary);
            }
            else
            {
                _logger.LogInformation("Sync now pressed on this computer finished: {Summary}", summary);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The details are in the log; the page says only that it failed.
            _logger.LogError(ex, "Sync now pressed on this computer failed.");
            LastLocal = new AgentSyncReport { CompletedAt = DateTimeOffset.Now, Summary = "It failed. The agent's log says why." };
            return;
        }

        LastLocal = new AgentSyncReport { CompletedAt = DateTimeOffset.Now, Summary = summary };

        // The next round of each loop starts counting from now, and the server hears of it at once.
        _devices.Reschedule();
        _folders.Reschedule();
        _heartbeat.Wake();
    }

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
            if (request.Id <= _runtime.SyncHandledId || IsRunning)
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

        if (await ReadAndSendAsync(cancellationToken) is not { } outcome)
        {
            // The agent is stopping. The report is kept and sent when it is back, so the request does not wait for ever; asking again is the person's.
            _logger.LogWarning("Sync now {RequestId} was interrupted because the agent is stopping.", request.Id);
            _runtime.SyncFinished(new AgentSyncReport { RequestId = request.Id, CompletedAt = DateTimeOffset.Now, Summary = "Interrupted: the agent was stopped before it finished." });
            return;
        }

        if (outcome.HadProblems)
        {
            _logger.LogWarning("Sync now {RequestId} finished with problems: {Summary}", request.Id, outcome.Summary);
        }
        else
        {
            _logger.LogInformation("Sync now {RequestId} finished: {Summary}", request.Id, outcome.Summary);
        }

        _runtime.SyncFinished(new AgentSyncReport { RequestId = request.Id, CompletedAt = DateTimeOffset.Now, Summary = outcome.Summary });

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

    // Reads every machine and folder, has what was read sent, and waits (a while at most) until it has gone. Null when the agent is stopping.
    private async Task<SyncOutcome?> ReadAndSendAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _devices.RunRoundAsync(cancellationToken) + await _folders.RunRoundAsync(cancellationToken);

            // What was read is in the outbox: have it sent now.
            _outboxSignal.Set();
            var waiting = await WaitForOutboxAsync(cancellationToken);
            return new SyncOutcome(Summary(result, waiting), result.Failed > 0 || waiting > 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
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

    private sealed record SyncOutcome(string Summary, bool HadProblems);
}
