using System.Formats.Tar;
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
    private const string Installer = "robeem-agent-win-x64.msi";
    private const string LinuxArchive = "robeem-agent-linux-x64.tar.gz";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-agent-api-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGateway _gateway = new();
    private readonly FakeAgentService _agents = new();
    private readonly FakeShares _shares = new();
    private readonly TestApi _api;

    public AttendanceAgentApiTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, Installer), "not really an installer");
        File.WriteAllBytes(Path.Combine(_folder, LinuxArchive), PublishedLinuxArchive());

        _api = TestApi.Start(services =>
        {
            services.AddSingleton<ITenantRegistry>(new FakeRegistry());
            services.AddSingleton<ITenantScopeFactory>(new FakeScopes(_gateway));
            services.AddSingleton<IAttendanceAgentService>(_agents);
            services.AddSingleton<IAgentShareCredentialResolver>(_shares);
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
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/configuration", TestApi.As(1, role))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/configuration", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/attendance/agents/1/sync-now", TestApi.As(1, role))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/attendance/agents/platforms", TestApi.As(1, role))).StatusCode);
        Assert.Equal(0, _agents.TokensIssued);
        Assert.Equal(0, _agents.SyncsRequested);
    }

    [Fact]
    public async Task APackage_IsTheAgentWithThisTenantsConfigurationAndANewToken()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("robeem-agent-demo-key1-win-x64.zip", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(1, _agents.TokensIssued);

        // The installer and the sealed configuration, and nothing else: no README, no plain-text agent.json.
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        Assert.Equal(["agent.bin", Installer], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal("not really an installer", Read(zip, Installer));

        var sealedConfig = ReadBytes(zip, "agent.bin");
        Assert.True(AgentConfigProtection.IsPackageFormat(sealedConfig));
        Assert.DoesNotContain("rbm_key1", global::System.Text.Encoding.UTF8.GetString(sealedConfig), StringComparison.Ordinal);

        using var config = JsonDocument.Parse(AgentConfigProtection.Unprotect(sealedConfig));
        var agent = config.RootElement.GetProperty("Agent");
        Assert.Equal(
            ("https://attendance.example.com", "demo", "key1", "rbm_key1_issued-token", "Office PC"),
            (agent.GetProperty("BaseUrl").GetString(), agent.GetProperty("TenantId").GetString(), agent.GetProperty("AgentKey").GetString(), agent.GetProperty("Token").GetString(), agent.GetProperty("Name").GetString()));
    }

    [Fact]
    public async Task ALinuxPackage_IsThePublishedArchiveWithTheSealedConfigurationInsideItAndTheRightModes()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package?platform=linux-x64", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("robeem-agent-demo-key1-linux-x64.tar.gz", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(1, _agents.TokensIssued);

        var entries = new Dictionary<string, (UnixFileMode Mode, byte[] Content)>();
        using (var gzip = new GZipStream(await response.Content.ReadAsStreamAsync(), CompressionMode.Decompress))
        using (var reader = new TarReader(gzip))
        {
            while (reader.GetNextEntry() is { EntryType: TarEntryType.RegularFile } entry)
            {
                using var content = new MemoryStream();
                entry.DataStream!.CopyTo(content);
                entries[entry.Name] = (entry.Mode, content.ToArray());
            }
        }

        Assert.Equal(["robeem-agent/agent.bin", "robeem-agent/install.sh", "robeem-agent/robeem.Agent"], entries.Keys.Order(StringComparer.Ordinal));
        Assert.True(entries["robeem-agent/install.sh"].Mode.HasFlag(UnixFileMode.UserExecute));
        Assert.True(entries["robeem-agent/robeem.Agent"].Mode.HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, entries["robeem-agent/agent.bin"].Mode);

        using var config = JsonDocument.Parse(AgentConfigProtection.Unprotect(entries["robeem-agent/agent.bin"].Content));
        Assert.Equal("rbm_key1_issued-token", config.RootElement.GetProperty("Agent").GetProperty("Token").GetString());
    }

    [Fact]
    public async Task APlatformThatIsUnknownIs400_OneThatIsNotPublishedIs409_AndNeitherReplacesTheToken()
    {
        var unknown = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package?platform=solaris-sparc", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));
        var notPublished = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package?platform=osx-arm64", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, notPublished.StatusCode);
        Assert.Contains("macOS Apple silicon", await notPublished.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, _agents.TokensIssued);
    }

    [Fact]
    public async Task ThePlatformList_SaysWhichInstallersThisServerHasPublished()
    {
        var response = await _api.Send(HttpMethod.Get, "api/attendance/agents/platforms", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var platforms = (await response.Content.ReadFromJsonAsync<List<AgentPlatformItem>>())!;
        Assert.Equal(AgentPlatforms.All.Select(p => p.Key), platforms.Select(p => p.Key));
        Assert.Equal(["linux-x64", "win-x64"], platforms.Where(p => p.Available).Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task SyncNow_IsAcceptedForAnOnlineAgent_AndRefusedWithTheReasonWhenItCannotBeAsked()
    {
        var administrator = TestApi.As(1, AttendanceRoles.IntegrationAdministrator);

        var accepted = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/sync-now", administrator);
        _agents.SyncRefusal = "The agent is not online.";
        var refused = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/sync-now", administrator);
        var missing = await _api.Send(HttpMethod.Post, "api/attendance/agents/99/sync-now", administrator);

        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("The agent is not online.", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(1, _agents.SyncsRequested);
    }

    [Fact]
    public async Task Delete_Is204ForAnAgentNothingUses_AndRefusedWithTheReasonOtherwise()
    {
        var administrator = TestApi.As(1, AttendanceRoles.IntegrationAdministrator);

        var deleted = await _api.Send(HttpMethod.Delete, "api/attendance/agents/1", administrator);
        _agents.DeleteRefusal = "A connection of 'Office machines' uses this agent.";
        var refused = await _api.Send(HttpMethod.Delete, "api/attendance/agents/1", administrator);
        var missing = await _api.Send(HttpMethod.Delete, "api/attendance/agents/99", administrator);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("uses this agent", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(1, _agents.Deleted);
    }

    [Theory]
    [InlineData(AttendanceRoles.Employee)]
    [InlineData(AttendanceRoles.Manager)]
    [InlineData(AttendanceRoles.HRAdministrator)]
    [InlineData(AttendanceRoles.PayrollAdministrator)]
    public async Task OnlyAnIntegrationAdministrator_DeletesAnAgent(string role)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Delete, "api/attendance/agents/1", TestApi.As(1, role))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.Send(HttpMethod.Delete, "api/attendance/agents/1", null)).StatusCode);
        Assert.Equal(0, _agents.Deleted);
    }

    [Fact]
    public async Task APackage_CarriesTheShareSignIns_InsideTheSealedConfigurationOnly()
    {
        _shares.Answer = new([new AgentShareSecret("ZK-FLD-01", "DOMAIN\\svc", "s3cret-password")]);

        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        var sealedConfig = ReadBytes(zip, "agent.bin");
        Assert.DoesNotContain("s3cret-password", global::System.Text.Encoding.UTF8.GetString(sealedConfig), StringComparison.Ordinal);
        using var config = JsonDocument.Parse(AgentConfigProtection.Unprotect(sealedConfig));
        var share = config.RootElement.GetProperty("Shares").GetProperty("ZK-FLD-01");
        Assert.Equal(("DOMAIN\\svc", "s3cret-password"), (share.GetProperty("UserName").GetString(), share.GetProperty("Password").GetString()));
    }

    [Fact]
    public async Task TheConfigurationAlone_IsTheSealedAgentBin_WithTheShareSignInsAndANewToken()
    {
        _shares.Answer = new([new AgentShareSecret("ZK-FLD-01", "DOMAIN\\svc", "s3cret-password")]);

        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/configuration", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("agent.bin", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(1, _agents.TokensIssued);
        var sealedConfig = await response.Content.ReadAsByteArrayAsync();
        Assert.True(AgentConfigProtection.IsPackageFormat(sealedConfig));
        Assert.DoesNotContain("s3cret-password", global::System.Text.Encoding.UTF8.GetString(sealedConfig), StringComparison.Ordinal);
        using var config = JsonDocument.Parse(AgentConfigProtection.Unprotect(sealedConfig));
        Assert.Equal("rbm_key1_issued-token", config.RootElement.GetProperty("Agent").GetProperty("Token").GetString());
        Assert.Equal("s3cret-password", config.RootElement.GetProperty("Shares").GetProperty("ZK-FLD-01").GetProperty("Password").GetString());
    }

    [Fact]
    public async Task AConfigurationWithNoShareSignIns_HasNoSharesSection()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/configuration", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        using var config = JsonDocument.Parse(AgentConfigProtection.Unprotect(await response.Content.ReadAsByteArrayAsync()));
        Assert.False(config.RootElement.TryGetProperty("Shares", out _));
    }

    [Theory]
    [InlineData("api/attendance/agents/1/package")]
    [InlineData("api/attendance/agents/1/configuration")]
    public async Task ASignInThatCannotBeMade_Is409WithTheReason_AndTheAgentsTokenIsLeftAlone(string url)
    {
        _shares.Answer = new([], "The secret 'hr-share' of the folder 'HR exports' is not configured on the server. Nothing was changed.");

        var response = await _api.Send(HttpMethod.Post, url, TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("hr-share", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, _agents.TokensIssued);
    }

    [Fact]
    public async Task AConfigurationForAMissingAgent_Is404_AndNoTokenIsIssued()
    {
        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/99/configuration", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, _agents.TokensIssued);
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
        File.Delete(Path.Combine(_folder, Installer));

        var response = await _api.Send(HttpMethod.Post, "api/attendance/agents/1/package", TestApi.As(1, AttendanceRoles.IntegrationAdministrator));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("publish-agent.ps1", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, _agents.TokensIssued);
    }

    // What scripts/publish-agent.ps1 makes for Linux, as a Windows computer makes it: a folder with the program and the installer, no exec bits.
    private static byte[] PublishedLinuxArchive()
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var name in new[] { "robeem-agent/robeem.Agent", "robeem-agent/install.sh" })
            {
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    DataStream = new MemoryStream(global::System.Text.Encoding.UTF8.GetBytes("content of " + name)),
                });
            }
        }

        return output.ToArray();
    }

    private static string Read(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static byte[] ReadBytes(ZipArchive zip, string name)
    {
        using var content = new MemoryStream();
        using var entry = zip.GetEntry(name)!.Open();
        entry.CopyTo(content);
        return content.ToArray();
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

    // Answers as told: the share sign-ins an agent's configuration carries, or the reason it cannot be made.
    private sealed class FakeShares : IAgentShareCredentialResolver
    {
        public AgentShareResolution Answer { get; set; } = new([]);

        public Task<AgentShareResolution> ResolveAsync(string agentKey, CancellationToken cancellationToken) => Task.FromResult(Answer);
    }

    private sealed class FakeAgentService : IAttendanceAgentService
    {
        public int TokensIssued { get; private set; }

        public int SyncsRequested { get; private set; }

        /// <summary>Gets or sets the reason a <i>Sync now</i> is refused with; null: it is accepted.</summary>
        public string? SyncRefusal { get; set; }

        public int Deleted { get; private set; }

        /// <summary>Gets or sets the reason a delete is refused with; null: it is deleted.</summary>
        public string? DeleteRefusal { get; set; }

        public Task<AgentSyncRequestResult> RequestSyncAsync(int id, CancellationToken cancellationToken)
        {
            if (id != 1)
            {
                return Task.FromResult(new AgentSyncRequestResult(AgentSyncOutcome.NotFound));
            }

            if (SyncRefusal is not null)
            {
                return Task.FromResult(new AgentSyncRequestResult(AgentSyncOutcome.Refused, SyncRefusal));
            }

            SyncsRequested++;
            return Task.FromResult(new AgentSyncRequestResult(AgentSyncOutcome.Requested));
        }

        public Task<AgentDeleteResult> DeleteAsync(int id, CancellationToken cancellationToken)
        {
            if (id != 1)
            {
                return Task.FromResult(new AgentDeleteResult(AgentDeleteOutcome.NotFound));
            }

            if (DeleteRefusal is not null)
            {
                return Task.FromResult(new AgentDeleteResult(AgentDeleteOutcome.Refused, DeleteRefusal));
            }

            Deleted++;
            return Task.FromResult(new AgentDeleteResult(AgentDeleteOutcome.Deleted));
        }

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
