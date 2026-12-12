using System.Globalization;
using Microsoft.Extensions.Options;
using robeem.Agent.Drivers;
using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Reads every machine the server assigned to this agent, round after round. What is new goes into the outbox first; only then does the
/// agent count it as taken. A machine that fails is noted and the others are read anyway.
/// </summary>
public sealed class DevicePoller : BackgroundService
{
    /// <summary>The name this loop goes by in <see cref="AgentRuntime.SetNextRound"/>.</summary>
    public const string Source = "devices";

    private readonly AgentRuntime _runtime;
    private readonly AgentStateStore _state;
    private readonly Outbox _outbox;
    private readonly OutboxSignal _signal;
    private readonly DeviceDriverFactory _drivers;
    private readonly AgentOptions _options;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DevicePoller> _logger;

    // One round at a time: the timer's and a Sync now's must not read the same machine together.
    private readonly SemaphoreSlim _round = new(1, 1);
    private readonly WakeSignal _wake = new();

    public DevicePoller(
        AgentRuntime runtime,
        AgentStateStore state,
        Outbox outbox,
        OutboxSignal signal,
        DeviceDriverFactory drivers,
        IOptions<AgentOptions> options,
        IConfiguration configuration,
        ILogger<DevicePoller> logger)
    {
        _runtime = runtime;
        _state = state;
        _outbox = outbox;
        _signal = signal;
        _drivers = drivers;
        _options = options.Value;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>Reads every machine now, whatever the timer says, and tells how it went. Waits for a round already running.</summary>
    public async Task<RoundResult> RunRoundAsync(CancellationToken cancellationToken)
    {
        await _round.WaitAsync(cancellationToken);
        try
        {
            var config = _runtime.Config;
            var results = await Task.WhenAll(config.Devices.Where(d => d.DriverKey != AgentProtocol.FolderDriver).Select(d => PollAsync(d, config, cancellationToken)));
            return results.Aggregate(default(RoundResult), (all, one) => all + one);
        }
        finally
        {
            _round.Release();
        }
    }

    /// <summary>Starts the wait for the next round again from now, after a round the timer did not start.</summary>
    public void Reschedule() => _wake.Wake();

    /// <summary>Reads one machine now. Public so the tests can drive a round without the timer.</summary>
    public async Task<RoundResult> PollAsync(AgentDeviceAssignment device, AgentConfigResponse config, CancellationToken cancellationToken)
    {
        _state.Update(device.DeviceId, s => (s.Name, s.ExternalDeviceId, s.Host) = (device.Name, device.ExternalDeviceId, device.Host));

        var driver = _drivers.Find(device.DriverKey);
        if (driver is null)
        {
            Fail(device, new DeviceReadException("Other", $"This agent has no driver for '{device.DriverKey}'. Install a newer agent."));
            return new RoundResult(1, 0, 0, 1);
        }

        DeviceReading reading;
        try
        {
            var commKey = _configuration.GetValue<int>($"Devices:{device.ExternalDeviceId}:CommKey");
            reading = await driver.ReadAsync(new DeviceTarget(device.Host, device.Port, commKey, TimeSpan.FromSeconds(_options.DeviceTimeoutSeconds)), cancellationToken);
        }
        catch (DeviceReadException ex)
        {
            Fail(device, ex);
            return new RoundResult(1, 0, 0, 1);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new RoundResult(1, 0, 0, 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reading {Device} failed unexpectedly.", device.Name);
            Fail(device, new DeviceReadException("Other", "The machine could not be read."));
            return new RoundResult(1, 0, 0, 1);
        }

        var before = _state.Get(device.DeviceId);
        var selection = PunchFilter.SelectNew(reading.Punches.ToList(), before.HighWater, before.Sent, DateTime.Now, _options.InitialLookbackDays);

        // The outbox is written first: a punch is counted as taken only once it is safe on disk.
        var size = Math.Clamp(config.MaxPunchesPerRequest, 1, AgentProtocol.MaxPunchesPerRequest);
        foreach (var chunk in selection.New.Chunk(size))
        {
            _outbox.Enqueue(new AgentPunchBatch
            {
                DeviceId = device.DeviceId,
                ExtractedAt = DateTimeOffset.Now,
                Punches = chunk.Select(p => new AgentPunch
                {
                    TransactionId = p.TransactionId,
                    EmployeeId = p.UserId,
                    Timestamp = p.Time.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                    Type = p.Type,
                }).ToList(),
            });
        }

        var now = DateTimeOffset.Now;
        _state.Update(device.DeviceId, s =>
        {
            s.ConnectionState = AgentProtocol.Connected;
            (s.ErrorCode, s.ErrorMessage, s.Firmware, s.LastContactAt) = (string.Empty, string.Empty, reading.Firmware, now);
            s.HighWater = selection.HighWater;
            s.Sent = selection.Sent;
            if (selection.New.Count > 0)
            {
                (s.LastExtractionAt, s.LastExtractionCount) = (now, selection.New.Count);
                s.TotalExtracted += selection.New.Count;
            }
        });

        if (selection.New.Count > 0)
        {
            _logger.LogInformation("Took {Count} punches from {Device}.", selection.New.Count, device.Name);
            _signal.Set();
        }

        return new RoundResult(1, selection.New.Count, 0, 0);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // A folder of exported files is not a machine: the FolderPoller takes it.
                await RunRoundAsync(stoppingToken);
                await WaitForNextRoundAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // The wait is told to the server (the agent's next extraction time) and starts again from now when a Sync now has just read the machines.
    private async Task WaitForNextRoundAsync(CancellationToken cancellationToken)
    {
        var due = DateTimeOffset.Now + Interval();
        while (true)
        {
            _runtime.SetNextRound(Source, _runtime.Config.Devices.Any(d => d.DriverKey != AgentProtocol.FolderDriver) ? due : null);
            var left = due - DateTimeOffset.Now;
            if (left <= TimeSpan.Zero || !await _wake.WaitAsync(left, cancellationToken))
            {
                return;
            }

            due = DateTimeOffset.Now + Interval();
        }
    }

    // With nothing to read yet, look again soon: the first configuration is on its way.
    private TimeSpan Interval()
    {
        var config = _runtime.Config;
        return TimeSpan.FromSeconds(config.Devices.Count == 0 ? 5 : Math.Clamp(config.PollIntervalSeconds, 5, 3600));
    }

    private void Fail(AgentDeviceAssignment device, DeviceReadException error)
    {
        _logger.LogWarning("{Device} could not be read ({Code}): {Message}", device.Name, error.Code, error.Message);
        _state.Update(device.DeviceId, s =>
        {
            s.ConnectionState = AgentProtocol.Unreachable;
            (s.ErrorCode, s.ErrorMessage) = (AgentProtocol.ErrorCodes.Contains(error.Code) ? error.Code : "Other", error.Message);
        });
    }
}
