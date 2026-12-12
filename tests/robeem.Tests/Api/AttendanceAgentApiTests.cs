using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using robeem.Api.Attendance.Agents;
using robeem.Api.Security;
using robeem.Application.Attendance;
using robeem.Application.Common;
using robeem.Application.Tenancy;
using robeem.Contracts.Attendance;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.Api;

/// <summary>
/// The office agent's endpoints over HTTP: nothing is accepted without the agent's token, a refusal never says why, and a request reaches
/// the gateway only as the agent it proved to be. The management endpoints and the package it downloads are held to the integration administrator.
/// </summary>
public sealed class AttendanceAgentApiTests : IAsyncDisposable
{
    private const string Token = "rbm_abc123_secret";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-agent-api-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGateway _gateway = new();
    private readonly FakeAgentService _agents = new();
    private readonly TestApi _api;

    public AttendanceAgentApiTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, AgentPackageOptions.InstallerName), "not really an installer");

        _api = TestApi.Start(services =>
        {
            services.AddSingleton<ITenantRegistry>(new FakeRegistry());
            services.AddSingleton<ITenantScopeFactory>(new FakeScopes(_gateway));
            services.AddSingleton<IAttendanceAgentService>(_agents);
            services.AddSingleton<ITenantContext>(new FakeTenantContext("demo"));
            services.AddSingleton(Options.Create(new AgentPackageOptions { PackagesFolder = _folder, PublicApiBaseUrl = "https://attendance.example.com/" }));
            services.AddSingleton<AgentPackageBuilder>();
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _api.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Everything_WithoutTheAgentsToken_IsTheSame401_WhateverIsWrong()
    {
        var unknownTenant = await Agent(HttpMethod.Get, "/api/agent/nobody/config", Token);
        var noToken = await Agent(HttpMethod.Get, "/api/agent/demo/config", null);
        var wrongToken = await Agent(HttpMethod.Get, "/api/agent/demo/config", "rbm_abc123_wrong");
        var notBearer = await _api.Client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/agent/demo/config") { Headers = { { "Authorization", Token } } });
        var heartbeat = await Agent(HttpMethod.Post, "/api/agent/demo/heartbeat", "rbm_abc123_wrong", new AgentHeartbeatRequest());
        var punches = await Agent(HttpMethod.Post, "/api/agent/demo/punches", "rbm_abc123_wrong", new AgentPunchBatch { DeviceId = 1 });

        Assert.All(new[] { unknownTenant, noToken, wrongToken, notBearer, heartbeat, punches }, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        var bodies = await Task.WhenAll(new[] { unknownTenant, wrongToken, punches }.Select(r => r.Content.ReadAsStringAsync()));
        Assert.All(bodies, body => Assert.Contains("The agent request was not accepted.", body, StringComparison.Ordinal));
        Assert.Empty(_gateway.Calls);
    }

    [Fact]
    public async Task AnAgentWithItsToken_ReadsItsConfiguration_SendsHeartbeats_AndSendsPunches()
    {
        var config = await Agent(HttpMethod.Get, "/api/agent/demo/config", Token);
        var heartbeat = await Agent(HttpMethod.Post, "/api/agent/demo/heartbeat", Token, new AgentHeartbeatRequest { AgentVersion = "1.0.0", MachineName = "PC", Devices = [new AgentDeviceStatus { DeviceId = 3, State = "Connected" }] });
        var punches = await Agent(HttpMethod.Post, "/api/agent/demo/punches", Token, new AgentPunchBatch { DeviceId = 3, Punches = [new AgentPunch { TransactionId = "t", EmployeeId = "7", Timestamp = "2026-12-07T08:00:00", Type = "IN" }] });

        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        Assert.Equal("Front door", (await config.Content.ReadFromJsonAsync<AgentConfigResponse>())!.Devices.Single().Name);
        Assert.Equal(HttpStatusCode.NoContent, heartbeat.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, punches.StatusCode);
        Assert.Equal(7, (await punches.Content.ReadFromJsonAsync<AttendanceIngestionResult>())!.BatchId);
        Assert.Equal(["config", "heartbeat:1.0.0:PC:1", "punches:3:1"], _gateway.Calls);
    }

    [Fact]
    public async Task ADeviceThatIsNotTheAgents_Is404_AndABatchThatCannotBeStored_Is400WithTheReason()
    {
        _gateway.Outcome = AgentPunchOutcome.UnknownDevice;
        var unknown = await Agent(HttpMethod.Post, "/api/agent/demo/punches", Token, new AgentPunchBatch { DeviceId = 9 });

        _gateway.Outcome = AgentPunchOutcome.Rejected;
        var rejected = await Agent(HttpMethod.Post, "/api/agent/demo/punches", Token, new AgentPunchBatch { DeviceId = 3 });

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("At most 2000 punches", await rejected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileFromAFolder_IsHandedToTheGatewayWhole_WithItsName_AndNeedsTheAgentsToken()
    {
        var unauthorized = await FileAsync(3, "export.csv", "a,b\r\n1,2\r\n", "rbm_abc123_wrong");
        var accepted = await FileAsync(3, "my export (1).csv", "a,b\r\n1,2\r\n", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(2, (await accepted.Content.ReadFromJsonAsync<AttendanceIngestionResult>())!.RecordsIngested);
        Assert.Equal(["file:3:my export (1).csv:a,b\r\n1,2\r\n"], _gateway.Calls);
    }

    [Fact]
    public async Task AFileTheServerWillNotTake_Is400WithTheReason_AndAFolderThatIsNotTheAgents_Is404()
    {
        _gateway.FileOutcome = AgentPunchOutcome.Rejected;
        var rejected = await FileAsync(3, "export.csv", "x", Token);
        _gateway.FileOutcome = AgentPunchOutcome.UnknownDevice;
        var unknown = await FileAsync(9, "export.csv", "x", Token);

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("has no timestamp column", await rejected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Theory]
    [InlineData(AttendanceRoles.Employee)]
    [InlineData(AttendanceRoles.Manager)]
    [InlineData(AttendanceRoles.HRAdministrator)]
    [InlineData(AttendanceRoles.PayrollAdministrator)]
    public async Task OnlyAnIntegrationAdministrator_ManagesAgentsAndDownloadsTheirPackages(string role)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/attendance/agents", TestApi.As(1, role))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, role))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", null)).StatusCode);
        Assert.Equal(0, _agents.TokensIssued);
    }

    [Fact]
    public async Task APackage_IsTheAgentWithThisTenantsConfigurationAndANewToken()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("robeem-agent-demo-key1.zip", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(1, _agents.TokensIssued);

        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        Assert.Equal(["README.txt", "agent.json", AgentPackageOptions.InstallerName], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal("not really an installer", Read(zip, AgentPackageOptions.InstallerName));

        using var config = JsonDocument.Parse(Read(zip, "agent.json"));
        var agent = config.RootElement.GetProperty("Agent");
        Assert.Equal(
            ("https://attendance.example.com", "demo", "key1", "rbm_key1_issued-token", "Office PC"),
            (agent.GetProperty("BaseUrl").GetString(), agent.GetProperty("TenantId").GetString(), agent.GetProperty("AgentKey").GetString(), agent.GetProperty("Token").GetString(), agent.GetProperty("Name").GetString()));

        // The installer is run, not a script, and the README says so.
        var readme = Read(zip, "README.txt");
        Assert.Contains(AgentPackageOptions.InstallerName, readme, StringComparison.Ordinal);
        Assert.DoesNotContain(".ps1", readme, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:5199/", readme, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingAgent_Is404_AndNoTokenIsIssued()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/99/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, _agents.TokensIssued);
    }

    [Fact]
    public async Task WhenTheServerHasNoPublishedAgent_ThePackageIs409_AndTheAgentsTokenIsLeftAlone()
    {
        File.Delete(Path.Combine(_folder, AgentPackageOptions.InstallerName));

        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("publish-agent.ps1", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, _agents.TokensIssued);
    }

    private static string Read(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private async Task<HttpResponseMessage> FileAsync(int deviceId, string name, string content, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/agent/demo/files/{deviceId}?name={Uri.EscapeDataString(name)}")
        {
            Content = new ByteArrayContent(global::System.Text.Encoding.UTF8.GetBytes(content)),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _api.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> Agent(HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _api.Client.SendAsync(request);
    }

    private sealed class FakeRegistry : ITenantRegistry
    {
        private readonly TenantDefinition _demo = new() { Id = "demo", Name = "Demo" };

        public IReadOnlyList<TenantDefinition> Tenants => [_demo];

        public TenantDefinition? DefaultTenant => _demo;

        public TenantDefinition PrimeTenant => _demo;

        public TenantDefinition? Find(string? tenantId) => string.Equals(tenantId, "demo", StringComparison.OrdinalIgnoreCase) ? _demo : null;
    }

    private sealed class FakeScopes : ITenantScopeFactory
    {
        private readonly IAgentGateway _gateway;

        public FakeScopes(IAgentGateway gateway)
        {
            _gateway = gateway;
        }

        public AsyncServiceScope CreateScope(string tenantId) =>
            new(new ServiceCollection().AddSingleton(_gateway).BuildServiceProvider().CreateScope());
    }

    private sealed class FakeTenantContext : ITenantContext
    {
        public FakeTenantContext(string tenantId)
        {
            TenantId = tenantId;
        }

        public string? TenantId { get; }
    }

    private sealed class FakeGateway : IAgentGateway
    {
        public List<string> Calls { get; } = [];

        public AgentPunchOutcome Outcome { get; set; } = AgentPunchOutcome.Accepted;

        public AgentPunchOutcome FileOutcome { get; set; } = AgentPunchOutcome.Accepted;

        public Task<AgentIdentity?> AuthenticateAsync(string? token, CancellationToken cancellationToken) =>
            Task.FromResult(token == Token ? new AgentIdentity(1, "abc123", "Office PC") : null);

        public Task<AgentConfigResponse> GetConfigAsync(AgentIdentity agent, string? remoteAddress, CancellationToken cancellationToken)
        {
            Calls.Add("config");
            return Task.FromResult(new AgentConfigResponse { Devices = [new AgentDeviceAssignment { DeviceId = 3, Name = "Front door", DriverKey = "zkteco", Host = "192.168.1.201" }] });
        }

        public Task RecordHeartbeatAsync(AgentIdentity agent, AgentHeartbeatRequest request, string? remoteAddress, CancellationToken cancellationToken)
        {
            Calls.Add($"heartbeat:{request.AgentVersion}:{request.MachineName}:{request.Devices.Count}");
            return Task.CompletedTask;
        }

        public Task<AgentFileReceipt> ReceiveFileAsync(AgentIdentity agent, int deviceId, string fileName, string filePath, string? remoteAddress, CancellationToken cancellationToken)
        {
            // The file is read here, while it exists: the controller deletes its temporary copy once the gateway answers.
            Calls.Add($"file:{deviceId}:{fileName}:{File.ReadAllText(filePath)}");
            return Task.FromResult(FileOutcome switch
            {
                AgentPunchOutcome.Accepted => new AgentFileReceipt(FileOutcome, new AttendanceIngestionResult { BatchId = 9, Status = "Succeeded", RecordsIngested = 2 }),
                AgentPunchOutcome.Rejected => new AgentFileReceipt(FileOutcome, Message: "The file has no timestamp column."),
                _ => new AgentFileReceipt(FileOutcome),
            });
        }

        public Task<AgentPunchReceipt> ReceivePunchesAsync(AgentIdentity agent, AgentPunchBatch batch, string? remoteAddress, CancellationToken cancellationToken)
        {
            Calls.Add($"punches:{batch.DeviceId}:{batch.Punches.Count}");
            return Task.FromResult(Outcome switch
            {
                AgentPunchOutcome.Accepted => new AgentPunchReceipt(Outcome, new AttendanceIngestionResult { BatchId = 7, Status = "Succeeded" }),
                AgentPunchOutcome.Rejected => new AgentPunchReceipt(Outcome, Message: "At most 2000 punches can be sent in one request."),
                _ => new AgentPunchReceipt(Outcome),
            });
        }
    }

    private sealed class FakeAgentService : IAttendanceAgentService
    {
        public int TokensIssued { get; private set; }

        public Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentItem>>([new AgentItem { Id = 1, Name = "Office PC", AgentKey = "key1" }]);

        public Task<AgentItem?> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(id == 1 ? new AgentItem { Id = 1, Name = "Office PC", AgentKey = "key1" } : null);

        public Task<SaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken) => Task.FromResult(SaveResult.Success(2));

        public Task<SaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken) => Task.FromResult(SaveResult.Success(id));

        public Task<AgentCredentials?> IssueTokenAsync(int id, CancellationToken cancellationToken)
        {
            if (id != 1)
            {
                return Task.FromResult<AgentCredentials?>(null);
            }

            TokensIssued++;
            return Task.FromResult<AgentCredentials?>(new AgentCredentials(1, "Office PC", "key1", "rbm_key1_issued-token"));
        }
    }
}
