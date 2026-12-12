using System.Runtime.InteropServices;
using robeem.Agent.Cloud;
using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Tells the server the agent is alive and what it found on each machine, and asks it what to do. The configuration is kept, so a
/// server that cannot be reached does not stop the agent from reading its machines.
/// </summary>
public sealed class HeartbeatWorker : BackgroundService
{
    private readonly CloudClient _cloud;
    private readonly AgentRuntime _runtime;
    private readonly AgentStateStore _state;
    private readonly ILogger<HeartbeatWorker> _logger;
    private readonly SyncNowCoordinator? _sync;
    private readonly HeartbeatSignal? _wake;

    public HeartbeatWorker(CloudClient cloud, AgentRuntime runtime, AgentStateStore state, ILogger<HeartbeatWorker> logger, SyncNowCoordinator? sync = null, HeartbeatSignal? wake = null)
    {
        _cloud = cloud;
        _runtime = runtime;
        _state = state;
        _logger = logger;
        _sync = sync;
        _wake = wake;
    }

    /// <summary>Asks the server for the configuration and tells it how things are. Public so a test can drive a round without the timer.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var config = await _cloud.GetConfigAsync(cancellationToken);
        if (config is null)
        {
            _runtime.Unreachable(_cloud.LastProblem);
            _logger.LogWarning("The server's configuration could not be read: {Problem}", _cloud.LastProblem);
            return;
        }

        _runtime.ConfigReceived(config);
        _state.Keep(config.Devices.Select(d => d.DeviceId).ToList());

        // A person pressed Sync now: it runs on its own, so this heartbeat is not held up by it.
        _sync?.Observe(config.SyncRequest, cancellationToken);

        var statuses = config.Devices
            .Select(d => _state.Get(d.DeviceId))
            .Where(s => s.ConnectionState is "Connected" or "Unreachable")
            .Select(s => new AgentDeviceStatus
            {
                DeviceId = s.DeviceId,
                State = s.ConnectionState,
                ErrorCode = s.ConnectionState == AgentProtocol.Unreachable ? s.ErrorCode : null,
                Firmware = string.IsNullOrEmpty(s.Firmware) ? null : s.Firmware,
            })
            .ToList();
        var request = new AgentHeartbeatRequest
        {
            AgentVersion = typeof(HeartbeatWorker).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
            MachineName = Environment.MachineName,
            Platform = RuntimeInformation.RuntimeIdentifier,
            NextExtractionAt = _runtime.NextExtractionAt,
            SyncReport = _runtime.SyncReport,
            Devices = statuses,
        };

        if (await _cloud.SendHeartbeatAsync(request, cancellationToken))
        {
            _runtime.Reached();
        }
        else
        {
            _runtime.Unreachable(_cloud.LastProblem);
            _logger.LogWarning("The heartbeat was not accepted: {Problem}", _cloud.LastProblem);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                // A finished Sync now wakes it, so the server hears of it at once.
                var pause = TimeSpan.FromSeconds(Math.Clamp(_runtime.Config.HeartbeatIntervalSeconds, 5, 600));
                if (_wake is null)
                {
                    await Task.Delay(pause, stoppingToken);
                }
                else
                {
                    await _wake.WaitAsync(pause, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
