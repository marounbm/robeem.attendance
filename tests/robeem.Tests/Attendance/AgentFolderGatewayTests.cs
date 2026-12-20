using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using robeem.Application.Attendance;
using robeem.Contracts.Attendance.Agent;
using robeem.DataModel;
using robeem.Infrastructure.Attendance.Providers;
using robeem.Infrastructure.Persistence;

namespace robeem.Tests.Attendance;

/// <summary>
/// A folder of exported files an office agent watches: the server hands the agent the folder, stores each file it sends like an uploaded one
/// (read by the connector's payload format), attributes every punch to the folder's device, and refuses what is not the agent's own folder.
/// </summary>
public sealed class AgentFolderGatewayTests : IDisposable
{
    private const string Csv = "transaction_id,employee_id,timestamp,type\r\nT1,7,2026-12-07 08:01:00,IN\r\nT2,7,2026-12-07 17:03:00,OUT\r\n";

    private readonly TestDatabase _database = new();
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddSingleton<ICustomFormatFileReader, CustomFormatFileReader>()
        .AddSingleton<ICustomFormatInterpreterFactory, CustomFormatInterpreterFactory>()
        .BuildServiceProvider();

    private readonly string _token;
    private readonly string _agentKey;
    private readonly int _folderId;
    private readonly int _machineId;
    private readonly int _otherAgentsFolderId;

    public AgentFolderGatewayTests()
    {
        _database.SeedAttendanceCatalog();
        (_agentKey, _token) = NewAgent("Office PC");
        var (otherKey, _) = NewAgent("Warehouse PC");

        using var db = _database.CreateContext(TestDatabase.TenantA);
        var folders = new AttendanceIntegration { ConnectorKey = "folder-agent", DisplayName = "Exports" };
        var folderConnection = new AttendanceConnection { Integration = folders, Name = "Office PC", IsDefault = true, Transport = AttendanceTransport.DeviceSdk, AuthMethod = ConnectionAuthMethod.AgentToken, Settings = $$"""{"agentId":"{{_agentKey}}"}""" };
        var otherConnection = new AttendanceConnection { Integration = folders, Name = "Warehouse PC", Transport = AttendanceTransport.DeviceSdk, AuthMethod = ConnectionAuthMethod.AgentToken, Settings = $$"""{"agentId":"{{otherKey}}"}""" };
        var folder = new AttendanceDevice { Integration = folders, ExternalDeviceId = "EXPORTS-1", Name = "Exports folder", TimeZoneId = "Asia/Beirut", Host = @"C:\Exports\Attendance" };
        var otherFolder = new AttendanceDevice { Integration = folders, Connection = otherConnection, ExternalDeviceId = "EXPORTS-2", Name = "Warehouse folder", TimeZoneId = "Asia/Beirut", Host = @"D:\Drop" };

        var machines = new AttendanceIntegration { ConnectorKey = "zkteco", DisplayName = "Machines" };
        var machineConnection = new AttendanceConnection { Integration = machines, Name = "Office PC", IsDefault = true, Transport = AttendanceTransport.DeviceSdk, AuthMethod = ConnectionAuthMethod.AgentToken, Settings = $$"""{"agentId":"{{_agentKey}}"}""" };
        var machine = new AttendanceDevice { Integration = machines, ExternalDeviceId = "ZK-1", Name = "Front door", TimeZoneId = "Asia/Beirut", Host = "192.168.1.201" };

        db.AddRange(folderConnection, otherConnection, folder, otherFolder, machineConnection, machine);
        db.Add(new ExternalEmployeeIdMapping
        {
            Device = folder,
            ExternalEmployeeId = "7",
            Employee = new Profile { EmployeeNumber = "E-7", FirstName = "Sam", LastName = "Seven", Title = "Sam Seven" },
        });
        db.SaveChanges();
        (_folderId, _machineId, _otherAgentsFolderId) = (folder.Id, machine.Id, otherFolder.Id);
    }

    public void Dispose()
    {
        _services.Dispose();
        _database.Dispose();
    }

    [Theory]
    [InlineData("folder-agent", "folder")]
    [InlineData("folder-zkteco-agent", "folder")]
    [InlineData("zkteco-agent", "zkteco")]
    [InlineData("generic-csv", null)]
    [InlineData("-agent", null)]
    public void TheDriverOfAConnector_IsFolderForEveryFolderConnector(string connectorKey, string? driver) =>
        Assert.Equal(driver, AgentConnectors.DriverOf(connectorKey));

    [Theory]
    [InlineData("zkteco", @"C:\Exports", "folder")]
    [InlineData("zkteco", @"\\server\share\Exports", "folder")]
    [InlineData("zkteco", "/srv/exports", "folder")]
    [InlineData("zkteco", "192.168.1.201", "zkteco")]
    [InlineData("zkteco", "clock.office.local", "zkteco")]
    [InlineData("generic-csv", @"D:\Drop", "folder")]
    [InlineData("zkteco-agent", "192.168.1.201", "zkteco")]
    [InlineData("folder-zkteco-agent", "192.168.1.201", "folder")]
    public void TheDriverOfADevice_IsItsFolderWhenItsAddressIsAPath_ElseTheConnectors(string connectorKey, string host, string driver) =>
        Assert.Equal(driver, AgentConnectors.DriverOf(connectorKey, host));

    [Theory]
    [InlineData("relative\\folder")]
    [InlineData("C:")]
    [InlineData("1:\\x")]
    [InlineData("")]
    public void AnAddressThatIsNotAFullPath_IsNotAFolder(string host) =>
        Assert.False(AgentConnectors.LooksLikeFolderPath(host));

    [Fact]
    public async Task TheAgentIsToldOfItsFolders_WithTheFoldersPathAsItsAddress()
    {
        var agent = (await AuthenticateAsync())!;
        using var db = _database.CreateContext(TestDatabase.TenantA);

        var config = await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None);

        var folder = config.Devices.Single(d => d.DeviceId == _folderId);
        Assert.Equal((AgentProtocol.FolderDriver, @"C:\Exports\Attendance", "Asia/Beirut"), (folder.DriverKey, folder.Host, folder.TimeZoneId));
        Assert.Equal(["zkteco"], config.Devices.Where(d => d.DeviceId == _machineId).Select(d => d.DriverKey));
        Assert.DoesNotContain(config.Devices, d => d.DeviceId == _otherAgentsFolderId);
    }

    [Fact]
    public async Task AFile_IsStoredLikeAnUpload_ReadByTheConnectorsFormat_AndEveryPunchBelongsToTheFoldersDevice()
    {
        var agent = (await AuthenticateAsync())!;

        AgentFileReceipt receipt;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            receipt = await ReceiveAsync(db, agent, _folderId, "export-2026-12-07.csv", Csv);
        }

        Assert.Equal(AgentPunchOutcome.Accepted, receipt.Outcome);
        Assert.Equal((2, 0), (receipt.Result!.RecordsIngested, receipt.Result.RecordsFailed));

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var batch = check.AttendanceProcessingBatches.Single();
        Assert.Equal((AttendanceBatchType.ManualUpload, "Generic CSV"), (batch.BatchType, batch.PayloadFormatName));
        var rows = check.RawAttendanceTransactions.OrderBy(r => r.Id).ToList();
        Assert.Equal(["T1", "T2"], rows.Select(r => r.ExternalTransactionId));
        Assert.All(rows, r => Assert.Equal(_folderId, r.DeviceId));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 6, 1, 0, TimeSpan.Zero), rows[0].TransactionTimestampParsed);

        var upload = check.AttendanceUploadedFiles.Single();
        Assert.Equal(("export-2026-12-07.csv", null), (upload.FileName, upload.UploadedById));
        Assert.Equal(64, upload.Sha256.Length);

        var device = check.AttendanceDevices.Single(d => d.Id == _folderId);
        Assert.Equal((2, 2L, DeviceConnectionState.Connected), (device.LastExtractionCount, device.TotalExtractedCount, device.ConnectionState));
        Assert.Equal(AttendanceIntegrationHealth.Healthy, check.AttendanceIntegrations.Single(i => i.ConnectorKey == "folder-agent").HealthStatus);
    }

    [Fact]
    public async Task TheFilesPunches_AreNormalizedForTheEmployeeMappedOnTheFoldersDevice_InItsTimeZone()
    {
        var agent = (await AuthenticateAsync())!;
        int batchId;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            batchId = (await ReceiveAsync(db, agent, _folderId, "export.csv", Csv)).Result!.BatchId;
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var normalization = new NormalizationService(db, _database.CreateCatalogReader(), new NormalizedTransactionRecorder(db), new AttendancePolicyResolver(db), _services, NullLogger<NormalizationService>.Instance);
            await normalization.NormalizeBatchAsync(batchId, CancellationToken.None);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Empty(check.RawAttendanceTransactions.Where(r => r.ProcessingStatus == RawTransactionProcessingStatus.Failed));
        var normalized = check.NormalizedAttendanceTransactions.OrderBy(n => n.RawTransactionId).ToList();
        Assert.Equal([NormalizedEventType.CheckIn, NormalizedEventType.CheckOut], normalized.Select(n => n.NormalizedEventType));
        Assert.All(normalized, n => Assert.Equal(check.Profiles.Single(p => p.EmployeeNumber == "E-7").Id, n.EmployeeId));
        Assert.Equal(new DateTime(2026, 12, 7, 8, 1, 0), normalized[0].EventTimestampLocal);
    }

    [Fact]
    public async Task AMachine_AnotherAgentsFolder_AndAnUnknownDevice_AreNotFolders_AndNothingIsStored()
    {
        var agent = (await AuthenticateAsync())!;

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            foreach (var deviceId in new[] { _machineId, _otherAgentsFolderId, 9999 })
            {
                Assert.Equal(AgentPunchOutcome.UnknownDevice, (await ReceiveAsync(db, agent, deviceId, "export.csv", Csv)).Outcome);
            }
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Empty(check.AttendanceProcessingBatches);
        Assert.Empty(check.RawAttendanceTransactions);
        Assert.Empty(check.AttendanceUploadedFiles);
    }

    [Fact]
    public async Task AnEmptyFile_AndAFileThatCannotBeRead_AreRefusedWithTheReason_AndLeaveTheStatisticsAlone()
    {
        var agent = (await AuthenticateAsync())!;

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var empty = await ReceiveAsync(db, agent, _folderId, "empty.csv", string.Empty);
            var unreadable = await ReceiveAsync(db, agent, _folderId, "other.csv", "this,is,not\r\nan,attendance,export\r\n");

            Assert.Equal(AgentPunchOutcome.Rejected, empty.Outcome);
            Assert.Contains("content", empty.Message, StringComparison.Ordinal);
            Assert.Equal(AgentPunchOutcome.Rejected, unreadable.Outcome);
            Assert.False(string.IsNullOrWhiteSpace(unreadable.Message));
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var device = check.AttendanceDevices.Single(d => d.Id == _folderId);
        Assert.Equal((0, 0L, null), (device.LastExtractionCount, device.TotalExtractedCount, device.LastExtractionAt));
    }

    [Fact]
    public async Task TheSameFileSentAgain_IsStoredAgainAndReportedAsARepeat_SoAnAgentThatCrashedHalfWayLosesNothing()
    {
        var agent = (await AuthenticateAsync())!;
        AgentFileReceipt second;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            await ReceiveAsync(db, agent, _folderId, "export.csv", Csv);
            second = await ReceiveAsync(db, agent, _folderId, "export.csv", Csv);
        }

        Assert.Equal(AgentPunchOutcome.Accepted, second.Outcome);
        Assert.NotNull(second.Result!.SameFileUploadedAt);
        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal(4, check.RawAttendanceTransactions.Count());
    }

    private AgentGateway Gateway(RobeemDbContext db) =>
        new(db, new IngestionService(db, _database.CreateCatalogReader(), new RawPayloadSanitizer(Options.Create(new RawPayloadSanitizerOptions())), _services), TimeProvider.System, new AttendanceAuditTrail(db, new TestUser(7), TimeProvider.System), NullLogger<AgentGateway>.Instance);

    private async Task<AgentFileReceipt> ReceiveAsync(RobeemDbContext db, AgentIdentity agent, int deviceId, string name, string content)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, content);
            return await Gateway(db).ReceiveFileAsync(agent, deviceId, name, path, null, CancellationToken.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private async Task<AgentIdentity?> AuthenticateAsync()
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return await Gateway(db).AuthenticateAsync(_token, CancellationToken.None);
    }

    private (string Key, string Token) NewAgent(string name)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        var service = new AttendanceAgentService(db, new AttendanceAuditTrail(db, new TestUser(7), TimeProvider.System), new TestUser(7), TimeProvider.System, NullLogger<AttendanceAgentService>.Instance);
        var id = service.CreateAsync(new AgentInput { Name = name }, CancellationToken.None).GetAwaiter().GetResult().Id!.Value;
        var credentials = service.IssueTokenAsync(id, CancellationToken.None).GetAwaiter().GetResult()!;
        return (credentials.AgentKey, credentials.Token);
    }
}
