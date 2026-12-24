using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Drivers;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// What the agent does with a machine's log from one read to the next: a punch is taken once whatever its date, nothing is sent twice after a
/// restart or an upgrade, and a punch that is left out is said in the log.
/// </summary>
public sealed class PunchMemoryPollingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-punch-memory-" + Guid.NewGuid().ToString("N"));
    private readonly Machine _machine = new();
    private readonly CapturedLog _log = new();
    private readonly AgentOptions _options = new() { BaseUrl = "https://example.test", TenantId = "demo", Token = "rbm_x_y", AgentKey = "x", Name = "Office PC", InitialLookbackDays = 90 };

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task ABackDatedPunch_ArrivingAfterANewerOne_IsTakenOnce_AndTheNextReadTakesNothing()
    {
        _machine.Add("1001", DateTime.Now.AddMinutes(-30), "IN");
        Assert.Equal(1, (await PollAsync()).Punches);

        _machine.Add("1001", new DateTime(2026, 5, 5, 5, 0, 0), "IN");
        _machine.Add("22001", new DateTime(2026, 5, 5, 5, 0, 0), "IN");
        var late = await PollAsync(memoryDays: 0);
        var again = await PollAsync(memoryDays: 0);

        Assert.Equal((2, 0), (late.Punches, again.Punches));
        Assert.Equal(3L, State().TotalExtracted);
    }

    [Fact]
    public async Task RereadingTheSameLog_TakesNothing_AndARestartOfTheAgentDoesNotChangeThat()
    {
        _machine.Add("1001", DateTime.Now.AddHours(-3), "IN");
        _machine.Add("1001", DateTime.Now.AddHours(-1), "OUT");

        var first = await PollAsync();
        var second = await PollAsync();
        var afterRestart = await PollAsync();

        Assert.Equal((2, 0, 0), (first.Punches, second.Punches, afterRestart.Punches));
        Assert.Equal(2, Outbox().PunchesWaiting(1));
    }

    [Fact]
    public async Task AfterTheMachinesBufferIsCleared_TheNextPunchIsTaken_AndNothingOldIsSentAgain()
    {
        _machine.Add("1001", DateTime.Now.AddHours(-3), "IN");
        _machine.Add("1001", DateTime.Now.AddHours(-2), "OUT");
        await PollAsync();

        _machine.Punches.Clear();
        Assert.Equal(0, (await PollAsync()).Punches);
        _machine.Add("1001", DateTime.Now.AddMinutes(-1), "IN");
        var afterClearing = await PollAsync();
        var again = await PollAsync();

        Assert.Equal((1, 0), (afterClearing.Punches, again.Punches));
        Assert.Equal(3L, State().TotalExtracted);
    }

    [Fact]
    public async Task APunchOlderThanTheMachinesMemory_IsNotTaken_AndTheLogSaysWhy()
    {
        _machine.Add("1001", DateTime.Now.AddHours(-1), "IN");
        _machine.Add("1001", DateTime.Now.AddDays(-60), "IN");

        var poller = Poller();
        var result = await PollAsync(memoryDays: 30, poller);
        await PollAsync(memoryDays: 30, poller);
        await PollAsync(memoryDays: 30, poller);
        var unlimited = await PollAsync(memoryDays: 0, poller);

        Assert.Equal((1, 1), (result.Punches, unlimited.Punches));

        // Said when it is first met and when the counts change, not again while they stay the same.
        var warnings = _log.Lines.Where(l => l.Level == LogLevel.Warning).Select(l => l.Message).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains("2 read, 1 new, 0 skipped (already taken), 1 skipped (older than", warnings[0]);
        Assert.Contains("2 read, 0 new, 1 skipped (already taken), 1 skipped (older than", warnings[1]);
    }

    [Fact]
    public async Task TheLog_SaysWhatWasSkipped_ButNotTheSameThingEveryMinute()
    {
        _machine.Add("1001", DateTime.Now.AddHours(-3), "IN");
        _machine.Add("1001", DateTime.Now.AddHours(-2), "OUT");
        var poller = Poller();
        await PollAsync(poller: poller);
        _log.Lines.Clear();

        await PollAsync(poller: poller);
        await PollAsync(poller: poller);
        var quiet = _log.Lines.Count;
        _machine.Add("1002", DateTime.Now.AddMinutes(-1), "IN");
        await PollAsync(poller: poller);

        Assert.Equal(1, quiet);
        Assert.Equal("Front door: 2 read, 0 new, 2 skipped (already taken).", _log.Lines[0].Message);
        Assert.Equal("Front door: 3 read, 1 new, 2 skipped (already taken).", _log.Lines[1].Message);
    }

    [Fact]
    public async Task AnAgentUpgradedFromTheNewestPunchRule_SendsOnlyThePunchesItSkipped_NotEverythingAgain()
    {
        var newest = DateTime.Now.AddHours(-1);
        _machine.Add("1001", DateTime.Now.AddDays(-40), "IN");     // delivered long ago
        _machine.Add("1001", DateTime.Now.AddHours(-3), "IN");
        _machine.Add("1002", newest, "OUT");
        _machine.Add("22001", new DateTime(2026, 5, 5, 5, 0, 0), "IN"); // arrived after the newest, months behind: the earlier rule dropped it
        var recent = _machine.Punches[1];
        var last = _machine.Punches[2];
        new AgentStateStore(_folder).Update(1, s =>
        {
            s.HighWater = newest;
            s.Sent = new Dictionary<string, DateTime> { [recent.TransactionId] = recent.Time, [last.TransactionId] = last.Time };
        });

        var upgrade = await PollAsync(memoryDays: 0);
        var next = await PollAsync(memoryDays: 0);

        Assert.Equal((1, 0), (upgrade.Punches, next.Punches));
        Assert.Contains(Outbox().Waiting(null, 1, 200).Items, w => w.Punch.EmployeeId == "22001");
        Assert.Equal(1, Outbox().PunchesWaiting(1));
        var warning = Assert.Single(_log.Lines, l => l.Level == LogLevel.Warning);
        Assert.Contains("1 punches that the earlier version of the agent had skipped", warning.Message);
        Assert.Null(State().HighWater);
        Assert.Empty(State().Sent);
    }

    private static AgentDeviceAssignment Assignment(int memoryDays) =>
        new() { DeviceId = 1, ExternalDeviceId = "ZK-1", Name = "Front door", DriverKey = "zkteco", Host = "192.168.1.201", Port = 4370, TimeZoneId = "Asia/Beirut", PunchMemoryDays = memoryDays };

    private DeviceState State() => new AgentStateStore(_folder).Get(1);

    private Outbox Outbox() => new(_folder);

    // A poller and stores over the same folder: a new one is what an agent that was stopped and started again has.
    private DevicePoller Poller() => new(
        new AgentRuntime(_folder),
        new AgentStateStore(_folder),
        new PunchMemoryStore(_folder),
        new Outbox(_folder),
        new OutboxSignal(),
        new DeviceDriverFactory(new Dictionary<string, IDeviceDriver> { ["zkteco"] = _machine }),
        Options.Create(_options),
        new ConfigurationBuilder().Build(),
        _log);

    // Without a poller of its own, every read is made by a new one (the agent restarted in between).
    private Task<RoundResult> PollAsync(int memoryDays = 730, DevicePoller? poller = null) =>
        (poller ?? Poller()).PollAsync(Assignment(memoryDays), new AgentConfigResponse(), CancellationToken.None);

    private sealed class Machine : IDeviceDriver
    {
        public List<DevicePunch> Punches { get; } = [];

        public void Add(string user, DateTime time, string type) => Punches.Add(new DevicePunch(user, time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond)), type));

        public Task<DeviceReading> ReadAsync(DeviceTarget target, CancellationToken cancellationToken) =>
            Task.FromResult(new DeviceReading("fake 1.0", Punches.ToList()));
    }

    private sealed class CapturedLog : ILogger<DevicePoller>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }
}
