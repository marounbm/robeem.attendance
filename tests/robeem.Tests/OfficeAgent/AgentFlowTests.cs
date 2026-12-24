using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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
/// The agent end to end, with a machine and a server that are stand-ins: punches are taken once, wait on disk while the server is
/// out of reach, and are forgotten only when the server has confirmed them.
/// </summary>
public sealed class AgentFlowTests : IDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-agent-flow-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMachine _machine = new();
    private readonly FakeServer _server = new();
    private readonly AgentStateStore _state;
    private readonly Outbox _outbox;
    private readonly OutboxSignal _signal = new();
    private readonly AgentRuntime _runtime;
    private readonly CloudClient _cloud;
    private readonly AgentOptions _options = new() { BaseUrl = "https://example.test", TenantId = "demo", Token = "rbm_x_y", AgentKey = "x", Name = "Office PC", InitialLookbackDays = 0 };

    public AgentFlowTests()
    {
        _state = new AgentStateStore(_folder);
        _outbox = new Outbox(_folder);
        _runtime = new AgentRuntime(_folder);
        _cloud = new CloudClient(new HttpClient(_server) { BaseAddress = new Uri("https://example.test/") }, Options.Create(_options));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task APunchIsTakenOnce_QueuedBeforeItIsCounted_AndForgottenOnlyWhenTheServerConfirmsIt()
    {
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        _machine.Punches.Add(new DevicePunch("1002", new DateTime(2026, 12, 7, 8, 5, 0), null));

        await PollAsync();
        await PollAsync();

        var taken = _state.Get(1);
        Assert.Equal((2, 2L, "Connected"), (taken.LastExtractionCount, taken.TotalExtracted, taken.ConnectionState));
        Assert.NotNull(taken.LastExtractionAt);
        Assert.Equal(2, _outbox.PunchesWaiting(1));

        Assert.True(await Sender().DrainAsync(CancellationToken.None));

        Assert.Equal(0, _outbox.Count);
        var sent = Assert.Single(_server.Punches);
        Assert.Equal(1, sent.DeviceId);
        Assert.Equal(["1001", "1002"], sent.Punches.Select(p => p.EmployeeId));
        Assert.Equal(("2026-12-07T08:01:00", "IN", null), (sent.Punches[0].Timestamp, sent.Punches[0].Type, sent.Punches[1].Type));
        Assert.Equal(2L, _state.Get(1).TotalDelivered);
        Assert.Equal("Bearer rbm_x_y", _server.Authorization.Single());
    }

    [Fact]
    public async Task ANewPunchOnTheMachine_IsTheOnlyThingTheNextRoundTakes()
    {
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        await PollAsync();
        await Sender().DrainAsync(CancellationToken.None);

        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 17, 2, 0), "OUT"));
        await PollAsync();

        Assert.Equal(1, _state.Get(1).LastExtractionCount);
        Assert.Equal(2L, _state.Get(1).TotalExtracted);
        Assert.Equal(1, _outbox.PunchesWaiting(1));
    }

    [Fact]
    public async Task ABigLog_IsCutIntoRequestsThatFit()
    {
        for (var i = 0; i < 5; i++)
        {
            _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, i, 0), "IN"));
        }

        await PollAsync(maxPerRequest: 2);

        Assert.Equal(3, _outbox.Count);
        Assert.Equal(5, _outbox.PunchesWaiting(1));
    }

    [Fact]
    public async Task WhileTheServerIsOutOfReach_PunchesWaitOnDisk_AndGoOutOnceItIsBack()
    {
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        await PollAsync();
        _server.Down = true;

        Assert.False(await Sender().DrainAsync(CancellationToken.None));
        Assert.False(_runtime.ServerReachable);
        Assert.Equal(1, _outbox.Count);

        // A new process finds the same queue: nothing was lost with the old one.
        var restarted = new Outbox(_folder);
        _server.Down = false;
        Assert.True(await new OutboxSender(restarted, _signal, _cloud, _state, _runtime, NullLogger<OutboxSender>.Instance).DrainAsync(CancellationToken.None));

        Assert.Equal(0, restarted.Count);
        Assert.Single(_server.Punches);
        Assert.True(_runtime.ServerReachable);
    }

    [Fact]
    public async Task ABadToken_KeepsThePunchesAndSaysWhy()
    {
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        await PollAsync();
        _server.PunchStatus = HttpStatusCode.Unauthorized;

        Assert.False(await Sender().DrainAsync(CancellationToken.None));

        Assert.Equal(1, _outbox.Count);
        Assert.Contains("did not accept this agent's token", _cloud.LastProblem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ABatchTheServerRefuses_IsSetAside_SoItIsNotSentForEver(HttpStatusCode status)
    {
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        await PollAsync();
        _server.PunchStatus = status;

        Assert.True(await Sender().DrainAsync(CancellationToken.None));

        Assert.Equal(0, _outbox.Count);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "rejected")));
        Assert.Equal(0L, _state.Get(1).TotalDelivered);
    }

    [Fact]
    public async Task AMachineThatCannotBeRead_IsNotedWithAFixedCode_AndTheOtherMachinesAreStillRead()
    {
        _machine.Failure = new DeviceReadException("Timeout", "The machine did not answer in time.");
        var broken = Assignment(1, "Front door");
        var working = Assignment(2, "Dock", "ok");
        var poller = Poller(new Dictionary<string, IDeviceDriver> { ["zkteco"] = _machine, ["ok"] = new FakeMachine { Punches = { new DevicePunch("7", new DateTime(2026, 12, 7, 9, 0, 0), null) } } });
        var config = new AgentConfigResponse { Devices = [broken, working] };

        await Task.WhenAll(poller.PollAsync(broken, config, CancellationToken.None), poller.PollAsync(working, config, CancellationToken.None));

        var front = _state.Get(1);
        Assert.Equal(("Unreachable", "Timeout"), (front.ConnectionState, front.ErrorCode));
        Assert.Equal(("Connected", 1L), (_state.Get(2).ConnectionState, _state.Get(2).TotalExtracted));
        Assert.Equal(0, _outbox.PunchesWaiting(1));
    }

    [Fact]
    public async Task ADriverTheAgentDoesNotHave_IsReportedAsOther_NotAsACrash()
    {
        var poller = Poller(new Dictionary<string, IDeviceDriver>());

        await poller.PollAsync(Assignment(1, "Strange", "futurevendor"), new AgentConfigResponse(), CancellationToken.None);

        Assert.Equal(("Unreachable", "Other"), (_state.Get(1).ConnectionState, _state.Get(1).ErrorCode));
        Assert.Contains("futurevendor", _state.Get(1).ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHeartbeat_FetchesTheConfiguration_KeepsItOnDisk_AndReportsEachMachine()
    {
        _server.Config = new AgentConfigResponse { PollIntervalSeconds = 30, Devices = [Assignment(1, "Front door")] };
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        _machine.Firmware = "Ver 6.60";
        await PollAsync();

        await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);

        var beat = Assert.Single(_server.Heartbeats);
        var status = Assert.Single(beat.Devices);
        Assert.Equal((1, "Connected", "Ver 6.60"), (status.DeviceId, status.State, status.Firmware));
        Assert.Equal(Environment.MachineName, beat.MachineName);
        Assert.Equal(30, _runtime.Config.PollIntervalSeconds);

        // Without the server, a restarted agent still knows its machines.
        Assert.Equal("Front door", new AgentRuntime(_folder).Config.Devices.Single().Name);
    }

    [Fact]
    public async Task AServerThatCannotBeReached_LeavesTheLastConfigurationInForce_AndSaysSo()
    {
        _server.Config = new AgentConfigResponse { Devices = [Assignment(1, "Front door")] };
        var heartbeat = new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance);
        await heartbeat.RunOnceAsync(CancellationToken.None);

        _server.Down = true;
        await heartbeat.RunOnceAsync(CancellationToken.None);

        Assert.False(_runtime.ServerReachable);
        Assert.Equal("The server could not be reached.", _runtime.Problem);
        Assert.Single(_runtime.Config.Devices);
    }

    [Fact]
    public async Task AMachineTheServerNoLongerAssigns_IsForgotten()
    {
        _state.Update(9, s => s.Name = "Removed");
        _server.Config = new AgentConfigResponse { Devices = [Assignment(1, "Front door")] };
        _state.Update(1, s => s.Name = "Front door");

        await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);

        Assert.Equal(["Front door"], _state.Snapshot().Select(d => d.Name));
    }

    [Fact]
    public async Task TheStatusPage_ShowsEachMachinesConnectionLastExtractionAndCounts_InISODates_AndEscapesNames()
    {
        _server.Config = new AgentConfigResponse { Devices = [Assignment(1, "Front <door>")] };
        _machine.Punches.Add(new DevicePunch("1001", new DateTime(2026, 12, 7, 8, 1, 0), "IN"));
        _machine.Punches.Add(new DevicePunch("1002", new DateTime(2026, 12, 7, 8, 2, 0), "IN"));
        await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);
        await PollAsync();

        var status = StatusEndpoints.Build(_runtime, _state, _outbox, _options);
        var html = StatusEndpoints.Render(status);

        var row = Assert.Single(status.Devices);
        Assert.Equal(("Connected", 2, 2L, 2), (row.Connection, row.LastExtractionCount, row.TotalExtracted, row.Waiting));
        Assert.Equal(2, status.PunchesWaiting);
        Assert.Contains("Front &lt;door&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<door>", html, StringComparison.Ordinal);
        Assert.Matches(@"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}", html);
        Assert.DoesNotContain(_options.Token, html, StringComparison.Ordinal);

        // The waiting count leads to the punches themselves, a page at a time, and the page shows none of what is secret.
        Assert.Contains("href=\"/waiting\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/waiting?device=1\"", html, StringComparison.Ordinal);
        var waiting = WaitingEndpoints.Render(_outbox.Waiting(null, 1, 1), null, new Dictionary<int, string> { [1] = "Front <door>" });
        Assert.Contains("Page 1 of 2", waiting, StringComparison.Ordinal);
        Assert.Contains("1001", waiting, StringComparison.Ordinal);
        Assert.DoesNotContain("1002", waiting, StringComparison.Ordinal);
        Assert.Contains("2026-12-07 08:01:00", waiting, StringComparison.Ordinal);
        Assert.Contains("Front &lt;door&gt;", waiting, StringComparison.Ordinal);
        Assert.Contains("page=2&amp;pageSize=1", waiting, StringComparison.Ordinal);
        Assert.DoesNotContain(_options.Token, waiting, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoCheckInsAndTwoCheckOuts_WithTheSameTimes_AllReachTheServer_AndAreNotSentAgain()
    {
        // What a simulator does: the same user, second and type, twice.
        var in8 = new DateTime(2026, 12, 13, 8, 0, 0);
        var out18 = new DateTime(2026, 12, 13, 18, 0, 0);
        _machine.Punches.AddRange([new DevicePunch("500001", in8, "IN"), new DevicePunch("500001", in8, "IN"), new DevicePunch("500001", out18, "OUT"), new DevicePunch("500001", out18, "OUT")]);

        await PollAsync();
        Assert.True(await Sender().DrainAsync(CancellationToken.None));
        await PollAsync();
        Assert.True(await Sender().DrainAsync(CancellationToken.None));

        var sent = _server.Punches.SelectMany(b => b.Punches).ToList();
        Assert.Equal(4, sent.Count);
        Assert.Equal(4, sent.Select(p => p.TransactionId).Distinct().Count());
        Assert.Equal(4, _state.Get(1).TotalExtracted);
        Assert.Equal(4, _state.Get(1).TotalDelivered);
    }

    [Fact]
    public async Task AConnectionAttempt_SaysThatItWorked_HowLongItTook_AndWhatTheServerNamed()
    {
        _server.Config = new AgentConfigResponse { Devices = [Assignment(1, "Front door"), Assignment(2, "Back door")] };

        var attempt = await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);
        _runtime.ConnectAttempted(attempt);

        Assert.True(attempt.Succeeded);
        Assert.Equal((2, string.Empty), (attempt.Devices, attempt.Problem));
        Assert.True(attempt.Elapsed >= TimeSpan.Zero);
        var html = StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options));
        Assert.Contains("action=\"/connect-now\"", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/logs\">View the log files</a>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"ok\">Connected</span> to https://example.test", html, StringComparison.Ordinal);
        Assert.Contains("named 2 machines and folders", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConnectionAttemptThatFails_SaysWhy_WithTheReasonTheNetworkGave_AndNeverShowsTheToken()
    {
        _server.Down = true;

        var attempt = await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);
        _runtime.ConnectAttempted(attempt);

        Assert.False(attempt.Succeeded);
        Assert.Equal("The server could not be reached. (The server is down.)", attempt.Problem);
        var html = StatusEndpoints.Render(StatusEndpoints.Build(_runtime, _state, _outbox, _options));
        Assert.Contains("<span class=\"bad\">Could not connect</span>", html, StringComparison.Ordinal);
        Assert.Contains("The server is down.", html, StringComparison.Ordinal);
        Assert.DoesNotContain(_options.Token, html, StringComparison.Ordinal);

        // A server that answers again is connected again, and the page says so at the next press.
        _server.Down = false;
        _server.Config = new AgentConfigResponse();
        Assert.True((await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task ARejectedToken_IsTheReasonOfAConnectionAttempt_NotAGenericFailure()
    {
        _server.ConfigStatus = HttpStatusCode.Unauthorized;

        var attempt = await new HeartbeatWorker(_cloud, _runtime, _state, NullLogger<HeartbeatWorker>.Instance).RunOnceAsync(CancellationToken.None);

        Assert.False(attempt.Succeeded);
        Assert.Contains("did not accept this agent's token", attempt.Problem, StringComparison.Ordinal);
        Assert.Contains("installed from the latest package", attempt.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheConfigurationOfAPackage_IsCheckedBeforeTheAgentStarts()
    {
        Assert.Empty(_options.Validate());
        Assert.Contains(new AgentOptions { BaseUrl = "not a url", TenantId = "t", Token = "x" }.Validate(), p => p.Contains("BaseUrl", StringComparison.Ordinal));
        Assert.Contains(new AgentOptions { BaseUrl = "https://x", TenantId = string.Empty, Token = "x" }.Validate(), p => p.Contains("TenantId", StringComparison.Ordinal));
        Assert.Contains(new AgentOptions { BaseUrl = "https://x", TenantId = "t", Token = string.Empty }.Validate(), p => p.Contains("Token", StringComparison.Ordinal));
    }

    private static AgentDeviceAssignment Assignment(int id, string name, string driver = "zkteco") =>
        new() { DeviceId = id, ExternalDeviceId = $"ZK-{id}", Name = name, DriverKey = driver, Host = "192.168.1.20" + id, Port = 4370, TimeZoneId = "Asia/Beirut", PunchMemoryDays = 0 };

    private DevicePoller Poller(IDictionary<string, IDeviceDriver> drivers) =>
        new(_runtime, _state, new PunchMemoryStore(_folder), _outbox, _signal, new DeviceDriverFactory(drivers), Options.Create(_options), new ConfigurationBuilder().Build(), NullLogger<DevicePoller>.Instance);

    private OutboxSender Sender() => new(_outbox, _signal, _cloud, _state, _runtime, NullLogger<OutboxSender>.Instance);

    private Task PollAsync(int maxPerRequest = 2000) =>
        Poller(new Dictionary<string, IDeviceDriver> { ["zkteco"] = _machine })
            .PollAsync(Assignment(1, "Front door"), new AgentConfigResponse { MaxPunchesPerRequest = maxPerRequest }, CancellationToken.None);

    private sealed class FakeMachine : IDeviceDriver
    {
        public List<DevicePunch> Punches { get; } = [];

        public string Firmware { get; set; } = "fake 1.0";

        public DeviceReadException? Failure { get; set; }

        public Task<DeviceReading> ReadAsync(DeviceTarget target, CancellationToken cancellationToken) =>
            Failure is { } failure ? throw failure : Task.FromResult(new DeviceReading(Firmware, Punches.ToList()));
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public bool Down { get; set; }

        public HttpStatusCode ConfigStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode PunchStatus { get; set; } = HttpStatusCode.Accepted;

        public AgentConfigResponse Config { get; set; } = new();

        public List<AgentPunchBatch> Punches { get; } = [];

        public List<AgentHeartbeatRequest> Heartbeats { get; } = [];

        public List<string> Authorization { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("The server is down.");
            }

            Authorization.Add(request.Headers.Authorization?.ToString() ?? string.Empty);
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/config", StringComparison.Ordinal))
            {
                return Json(ConfigStatus, Config);
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (path.EndsWith("/heartbeat", StringComparison.Ordinal))
            {
                Heartbeats.Add(JsonSerializer.Deserialize<AgentHeartbeatRequest>(body, Web)!);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (PunchStatus is HttpStatusCode.Accepted)
            {
                Punches.Add(JsonSerializer.Deserialize<AgentPunchBatch>(body, Web)!);
            }

            return new HttpResponseMessage(PunchStatus);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value, Web), Encoding.UTF8, "application/json") };
    }
}
