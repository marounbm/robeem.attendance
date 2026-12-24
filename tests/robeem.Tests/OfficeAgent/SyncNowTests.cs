using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using robeem.Agent;
using robeem.Agent.Cloud;
using robeem.Agent.Drivers;
using robeem.Agent.Status;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// A person presses <i>Sync now</i> on the agent's own status page (and, for a request from an older server, the agent hears of it with its
/// next configuration): it reads its machines at once, sends what it took and writes what it did to its log. A request from the server is
/// reported back to it and is run once, however often the server repeats it.
/// </summary>
public sealed class SyncNowTests : IDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-sync-now-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMachine _machine = new();
    private readonly FakeServer _server = new();
    private readonly CapturedLog _log = new();
    private readonly AgentStateStore _state;
    private readonly Outbox _outbox;
    private readonly OutboxSignal _outboxSignal = new();
    private readonly HeartbeatSignal _heartbeatSignal = new();
    private readonly AgentRuntime _runtime;
    private readonly CloudClient _cloud;
    private readonly AgentOptions _options = new() { BaseUrl = "https://example.test", TenantId = "demo", Token = "rbm_x_y", AgentKey = "x", Name = "Office PC", InitialLookbackDays = 0 };

    public SyncNowTests()
    {
        _state = new AgentStateStore(_folder);
        _outbox = new Outbox(_folder);
        _runtime = new AgentRuntime(_folder);
        _cloud = new CloudClient(new HttpClient(_server) { BaseAddress = new Uri("https://example.test/") }, Options.Create(_options));
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        _machine.Punches.Add(new DevicePunch("1002", new DateTime(2026, 12, 7, 8, 5, 0), "OUT"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task ASyncNow_ReadsTheMachine_SendsWhatItTook_WritesItToTheLog_AndKeepsAReportForTheServer()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { Devices = [Assignment()] });
        using var sender = StartSender();

        await Coordinator().RunAsync(Request(3), CancellationToken.None);

        var sent = Assert.Single(_server.Punches);
        Assert.Equal(["1001", "1002"], sent.Punches.Select(p => p.EmployeeId));
        Assert.Equal(0, _outbox.Count);

        Assert.Contains(_log.Lines, l => l.StartsWith("Information: Sync now requested from the server by Maroun (request 3,", StringComparison.Ordinal));
        var finished = Assert.Single(_log.Lines, l => l.Contains("Sync now 3 finished:", StringComparison.Ordinal));
        Assert.StartsWith("Information:", finished, StringComparison.Ordinal);
        Assert.Contains("took 2 punches", finished, StringComparison.Ordinal);
        Assert.DoesNotContain(_options.Token, string.Join('\n', _log.Lines), StringComparison.Ordinal);

        var report = _runtime.SyncReport!;
        Assert.Equal(3, report.RequestId);
        Assert.Contains("took 2 punches", report.Summary, StringComparison.Ordinal);
        Assert.Equal(3, _runtime.SyncHandledId);
        Assert.Equal(2, _state.Get(1).TotalDelivered);
    }

    [Fact]
    public async Task ASyncNowPressedOnThisComputer_ReadsAndSends_IsLogged_IsRunOnceAtATime_AndLeavesTheServersRequestsAlone()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { Devices = [Assignment()] });
        _machine.Delay = TimeSpan.FromMilliseconds(200);
        using var sender = StartSender();
        var coordinator = Coordinator();

        Assert.True(coordinator.TryStartLocal(CancellationToken.None));
        Assert.True(coordinator.IsRunning);
        Assert.False(coordinator.TryStartLocal(CancellationToken.None));
        Assert.Contains("Sync now is running", StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options, coordinator)), StringComparison.Ordinal);

        await coordinator.Running!;

        Assert.Equal(1, _machine.Reads);
        var sent = Assert.Single(_server.Punches);
        Assert.Equal(["1001", "1002"], sent.Punches.Select(p => p.EmployeeId));
        Assert.Contains(_log.Lines, l => l.StartsWith("Information: Sync now pressed on this computer finished:", StringComparison.Ordinal));
        Assert.Contains("took 2 punches", coordinator.LastLocal!.Summary, StringComparison.Ordinal);

        // It has no request number: the server's numbering and the report it is waiting for are untouched.
        Assert.Equal(0, _runtime.SyncHandledId);
        Assert.Null(_runtime.SyncReport);

        var page = StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options, coordinator));
        Assert.Contains("action=\"/sync-now\"", page, StringComparison.Ordinal);
        Assert.Contains("Last <i>Sync now</i> on this computer", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Sync now is running", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALocalSyncNowThatFails_IsLogged_AndTheButtonComesBack()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { Devices = [Assignment()] });
        _machine.Failure = new DeviceReadException("Refused", "The machine refused the connection.");
        var coordinator = Coordinator();

        Assert.True(coordinator.TryStartLocal(CancellationToken.None));
        await coordinator.Running!;

        Assert.Contains(_log.Lines, l => l.StartsWith("Warning: Sync now pressed on this computer finished with problems:", StringComparison.Ordinal));
        Assert.False(coordinator.IsRunning);
        Assert.True(coordinator.TryStartLocal(CancellationToken.None));
        await coordinator.Running!;
    }

    [Theory]
    [InlineData("127.0.0.1:5199", null, true)]
    [InlineData("localhost:5199", "http://localhost:5199", true)]
    [InlineData("127.0.0.1:5199", "http://127.0.0.1:5199", true)]
    [InlineData("127.0.0.1:5199", "https://evil.example", false)]
    [InlineData("127.0.0.1:5199", "null", false)]
    [InlineData("evil.example:5199", null, false)]
    [InlineData("evil.example:5199", "http://evil.example:5199", false)]
    public void OnlyTheStatusPageItself_MayPressSyncNow(string host, string? origin, bool allowed)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Host = new Microsoft.AspNetCore.Http.HostString(host);
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        Assert.Equal(allowed, StatusEndpoints.IsFromThisComputersPage(context.Request));
    }

    [Fact]
    public async Task AMachineThatCannotBeRead_IsAWarningInTheLog_AndInTheReport()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { Devices = [Assignment()] });
        _machine.Failure = new DeviceReadException("Refused", "The machine refused the connection.");

        await Coordinator().RunAsync(Request(1), CancellationToken.None);

        Assert.Contains(_log.Lines, l => l.StartsWith("Warning: Sync now 1 finished with problems:", StringComparison.Ordinal));
        Assert.Contains("1 source could not be read or reached", _runtime.SyncReport!.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHeartbeat_RunsARequestOnce_ReportsItWithTheNextHeartbeat_AndForgetsTheReportWhenTheServerHasIt()
    {
        var coordinator = Coordinator();
        using var sender = StartSender();
        _server.Config = new AgentConfigResponse { Devices = [Assignment()], SyncRequest = Request(3) };
        var heartbeat = new HeartbeatWorker(_cloud, _runtime, _state, Microsoft.Extensions.Logging.Abstractions.NullLogger<HeartbeatWorker>.Instance, coordinator, _heartbeatSignal);

        await heartbeat.RunOnceAsync(CancellationToken.None);
        await coordinator.Running!;
        await heartbeat.RunOnceAsync(CancellationToken.None);

        // The server repeats the request until it has the report: the machine is still read only once.
        Assert.Equal(1, _machine.Reads);
        Assert.Equal(3, _server.Heartbeats[1].SyncReport!.RequestId);
        Assert.False(string.IsNullOrEmpty(_server.Heartbeats[1].Platform));

        _server.Config = new AgentConfigResponse { Devices = [Assignment()] };
        await heartbeat.RunOnceAsync(CancellationToken.None);

        Assert.Null(_runtime.SyncReport);
        Assert.Equal(1, _machine.Reads);

        // What the person sees on the computer stays, and a restarted agent does not run request 3 again.
        Assert.Equal(3, _runtime.LastSyncReport!.RequestId);
        Assert.Equal(3, new AgentRuntime(_folder).SyncHandledId);
        Assert.Contains("Last <i>Sync now</i> from the server", StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options)), StringComparison.Ordinal);
    }

    [Fact]
    public void ARequestAlreadyHandled_IsNotRunAgain()
    {
        _runtime.SyncStarted(5);
        var coordinator = Coordinator();

        coordinator.Observe(Request(5), CancellationToken.None);
        coordinator.Observe(Request(4), CancellationToken.None);

        Assert.Null(coordinator.Running);
        Assert.Equal(0, _machine.Reads);
    }

    [Fact]
    public async Task TheNextExtractionTime_IsTold_WhileTheMachinesAreWaitedFor_AndTheStatusPageShowsIt()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { PollIntervalSeconds = 30, Devices = [Assignment()] });
        var poller = Devices();
        var before = DateTimeOffset.Now;

        await poller.StartAsync(CancellationToken.None);
        DateTimeOffset? next = null;
        for (var i = 0; i < 100 && next is null; i++)
        {
            next = _runtime.NextExtractionAt;
            await Task.Delay(50);
        }

        await poller.StopAsync(CancellationToken.None);

        Assert.NotNull(next);
        Assert.InRange(next.Value - before, TimeSpan.FromSeconds(29), TimeSpan.FromSeconds(31));
        var row = Assert.Single(StatusEndpoints.Build(_runtime, _state, _outbox, _options).Devices);
        Assert.Equal(next, row.NextExtractionAt);
        Assert.Contains("Next extraction", StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMachineIsNotReadTwiceAtOnce_WhenASyncNowCoincidesWithTheTimer()
    {
        _runtime.ConfigReceived(new AgentConfigResponse { Devices = [Assignment()] });
        _machine.Delay = TimeSpan.FromMilliseconds(200);
        var poller = Devices();

        await Task.WhenAll(poller.RunRoundAsync(CancellationToken.None), poller.RunRoundAsync(CancellationToken.None));

        Assert.Equal(1, _machine.MaxConcurrentReads);
        Assert.Equal(2, _machine.Reads);
    }

    private static AgentDeviceAssignment Assignment() =>
        new() { DeviceId = 1, ExternalDeviceId = "ZK-1", Name = "Front door", DriverKey = "zkteco", Host = "192.168.1.201", Port = 4370, TimeZoneId = "Asia/Beirut", PunchMemoryDays = 0 };

    private static AgentSyncRequest Request(int id) => new() { Id = id, RequestedBy = "Maroun", RequestedAt = DateTimeOffset.Now };

    private DevicePoller Devices() =>
        new(_runtime, _state, new PunchMemoryStore(_folder), _outbox, _outboxSignal, new DeviceDriverFactory(new Dictionary<string, IDeviceDriver> { ["zkteco"] = _machine }), Options.Create(_options), new ConfigurationBuilder().Build(), Microsoft.Extensions.Logging.Abstractions.NullLogger<DevicePoller>.Instance);

    private FolderPoller Folders() =>
        new(_runtime, _state, _cloud, Options.Create(_options), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<FolderPoller>.Instance, new FolderShareAccess(ShareCredentialSet.Empty, new FakeShareConnector(ShareConnectOutcome.Connected)));

    private SyncNowCoordinator Coordinator() =>
        new(_runtime, Devices(), Folders(), _outbox, _outboxSignal, _heartbeatSignal, _log.Create<SyncNowCoordinator>(), drainTimeout: TimeSpan.FromSeconds(10));

    private OutboxSenderHandle StartSender()
    {
        var sender = new OutboxSender(_outbox, _outboxSignal, _cloud, _state, _runtime, Microsoft.Extensions.Logging.Abstractions.NullLogger<OutboxSender>.Instance);
        sender.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return new OutboxSenderHandle(sender);
    }

    private sealed class OutboxSenderHandle : IDisposable
    {
        private readonly OutboxSender _sender;

        public OutboxSenderHandle(OutboxSender sender)
        {
            _sender = sender;
        }

        public void Dispose() => _sender.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    private sealed class CapturedLog
    {
        public List<string> Lines { get; } = [];

        public ILogger<T> Create<T>() => new Logger<T>(this);

        private sealed class Logger<T> : ILogger<T>
        {
            private readonly CapturedLog _log;

            public Logger(CapturedLog log)
            {
                _log = log;
            }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (_log.Lines)
                {
                    _log.Lines.Add($"{logLevel}: {formatter(state, exception)}");
                }
            }
        }
    }

    private sealed class FakeMachine : IDeviceDriver
    {
        private int _concurrent;

        public List<DevicePunch> Punches { get; } = [];

        public DeviceReadException? Failure { get; set; }

        public TimeSpan Delay { get; set; }

        public int Reads { get; private set; }

        public int MaxConcurrentReads { get; private set; }

        public async Task<DeviceReading> ReadAsync(DeviceTarget target, CancellationToken cancellationToken)
        {
            var now = Interlocked.Increment(ref _concurrent);
            MaxConcurrentReads = Math.Max(MaxConcurrentReads, now);
            Reads++;
            try
            {
                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, cancellationToken);
                }

                return Failure is { } failure ? throw failure : new DeviceReading("fake 1.0", Punches.ToList());
            }
            finally
            {
                Interlocked.Decrement(ref _concurrent);
            }
        }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public AgentConfigResponse Config { get; set; } = new();

        public List<AgentPunchBatch> Punches { get; } = [];

        public List<AgentHeartbeatRequest> Heartbeats { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/config", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Config, Web), Encoding.UTF8, "application/json") };
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (path.EndsWith("/heartbeat", StringComparison.Ordinal))
            {
                Heartbeats.Add(JsonSerializer.Deserialize<AgentHeartbeatRequest>(body, Web)!);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            Punches.Add(JsonSerializer.Deserialize<AgentPunchBatch>(body, Web)!);
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }
}
