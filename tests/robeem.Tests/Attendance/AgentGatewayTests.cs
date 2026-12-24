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
/// An office agent proves itself by its token, reads only the devices its connections name, and its punches land as raw transactions
/// with the device's extraction statistics updated.
/// </summary>
public sealed class AgentGatewayTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ServiceProvider _adapters = new ServiceCollection()
        .AddKeyedSingleton<IAttendanceAdapter, GenericWebhookProvider>(GenericWebhookProvider.VendorKey)
        .AddKeyedSingleton<IAttendanceEventInterpreter, GenericWebhookInterpreter>(GenericWebhookProvider.VendorKey)
        .BuildServiceProvider();

    private readonly int _integrationId;
    private readonly int _frontDoorId;
    private readonly int _otherAgentsDeviceId;

    public AgentGatewayTests()
    {
        _database.SeedAttendanceCatalog();
        var (_, mainToken) = NewAgent("Office PC");
        var (otherKey, _) = NewAgent("Warehouse PC");
        MainToken = mainToken;

        using var db = _database.CreateContext(TestDatabase.TenantA);
        var integration = new AttendanceIntegration { ConnectorKey = "zkteco", DisplayName = "Office machines" };
        var main = new AttendanceConnection { Integration = integration, Name = "Office PC", IsDefault = true, Transport = AttendanceTransport.DeviceSdk, AuthMethod = ConnectionAuthMethod.AgentToken, Settings = $$"""{"agentId":"{{AgentKeyOf("Office PC")}}"}""" };
        var other = new AttendanceConnection { Integration = integration, Name = "Warehouse PC", Transport = AttendanceTransport.DeviceSdk, AuthMethod = ConnectionAuthMethod.AgentToken, Settings = $$"""{"agentId":"{{otherKey}}"}""" };
        var frontDoor = new AttendanceDevice { Integration = integration, ExternalDeviceId = "ZK-1", Name = "Front door", TimeZoneId = "Asia/Beirut", Host = "192.168.1.201", Port = 4370 };
        var dock = new AttendanceDevice { Integration = integration, Connection = other, ExternalDeviceId = "ZK-2", Name = "Loading dock", TimeZoneId = "Asia/Beirut", Host = "192.168.2.50" };
        db.AddRange(main, other, frontDoor, dock);
        db.SaveChanges();
        (_integrationId, _frontDoorId, _otherAgentsDeviceId) = (integration.Id, frontDoor.Id, dock.Id);
    }

    private string MainToken { get; }

    public void Dispose()
    {
        _adapters.Dispose();
        _database.Dispose();
    }

    [Fact]
    public void ATokenNamesItsAgent_AndIsOnlyEverStoredAsAHash()
    {
        var (key, token) = AgentTokens.Create();

        Assert.Equal(key, AgentTokens.KeyOf(token));
        Assert.True(AgentTokens.Matches(AgentTokens.Hash(token), token));
        Assert.False(AgentTokens.Matches(AgentTokens.Hash(token), token + "0"));
        Assert.False(AgentTokens.Matches(string.Empty, token));
        Assert.All(new[] { null, string.Empty, "rbm_", "rbm__x", "rbm_abc_", "abc_def" }, bad => Assert.Null(AgentTokens.KeyOf(bad)));
        Assert.DoesNotContain(token, AgentTokens.Hash(token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APackageTokenReplacesTheOne_Before_AndTheAuditEntryNeverHoldsIt()
    {
        var agentId = AgentId("Office PC");
        string first;
        string second;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            first = (await Agents(db).IssueTokenAsync(agentId, CancellationToken.None))!.Token;
            second = (await Agents(db).IssueTokenAsync(agentId, CancellationToken.None))!.Token;
        }

        Assert.NotEqual(first, second);
        Assert.Null(await AuthenticateAsync(first));
        Assert.NotNull(await AuthenticateAsync(second));

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal(AgentTokens.Hash(second), check.AttendanceAgents.Single(a => a.Id == agentId).TokenHash);
        Assert.All(check.AttendanceAuditLogs.Where(a => a.Action == AttendanceAuditActions.AgentChanged), a => Assert.DoesNotContain("rbm_", a.Details ?? string.Empty, StringComparison.Ordinal));
        Assert.Null(await Agents(check).IssueTokenAsync(999, CancellationToken.None));
    }

    [Fact]
    public async Task AgentNames_AreRequiredAndUnique()
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);

        var duplicate = await Agents(db).CreateAsync(new AgentInput { Name = " Office PC " }, CancellationToken.None);
        var empty = await Agents(db).CreateAsync(new AgentInput { Name = "  " }, CancellationToken.None);
        var renamedToOther = await Agents(db).UpdateAsync(AgentId("Office PC"), new AgentInput { Name = "Warehouse PC" }, CancellationToken.None);

        Assert.Contains(nameof(AgentInput.Name), duplicate.Errors.Keys);
        Assert.Contains(nameof(AgentInput.Name), empty.Errors.Keys);
        Assert.Contains(nameof(AgentInput.Name), renamedToOther.Errors.Keys);
    }

    [Fact]
    public async Task AnAgentThatNothingUses_IsDeleted_AndTheAuditLogKeepsThatItWas()
    {
        int spare;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            spare = (await Agents(db).CreateAsync(new AgentInput { Name = "Spare PC" }, CancellationToken.None)).Id!.Value;
            Assert.Equal(string.Empty, (await Agents(db).GetAsync(spare, CancellationToken.None))!.DeleteBlockedReason);
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(AgentDeleteOutcome.Deleted, (await Agents(db).DeleteAsync(spare, CancellationToken.None)).Outcome);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Null(await Agents(check).GetAsync(spare, CancellationToken.None));
        Assert.Contains(check.AttendanceAuditLogs.Where(a => a.Action == AttendanceAuditActions.AgentChanged).AsEnumerable(), a => a.Details!.Contains("'Spare PC'", StringComparison.Ordinal) && a.Details.Contains("deleted", StringComparison.Ordinal));
        Assert.Equal(AgentDeleteOutcome.NotFound, (await Agents(check).DeleteAsync(spare, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task AnAgentAConnectionNames_IsNotDeleted_EvenWhenTheConnectionIsSwitchedOff_AndSaysWhichIntegration()
    {
        var warehouse = AgentId("Warehouse PC");
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var connection = db.AttendanceConnections.Single(c => c.Name == "Warehouse PC");
            connection.IsActive = false;
            db.SaveChanges();
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var refused = await Agents(check).DeleteAsync(warehouse, CancellationToken.None);
        var item = (await Agents(check).GetAsync(warehouse, CancellationToken.None))!;

        Assert.Equal(AgentDeleteOutcome.Refused, refused.Outcome);
        Assert.Contains("'Office machines'", refused.Message, StringComparison.Ordinal);
        Assert.Equal(refused.Message, item.DeleteBlockedReason);
        Assert.NotNull(check.AttendanceAgents.SingleOrDefault(a => a.Id == warehouse));
    }

    [Fact]
    public async Task AnOnlineAgent_IsNotDeletedUntilItIsSwitchedOff()
    {
        int spare;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            spare = (await Agents(db).CreateAsync(new AgentInput { Name = "Spare PC" }, CancellationToken.None)).Id!.Value;
            db.AttendanceAgents.Single(a => a.Id == spare).LastSeenAt = DateTime.Now;
            db.SaveChanges();
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var refused = await Agents(check).DeleteAsync(spare, CancellationToken.None);
        Assert.Equal(AgentDeleteOutcome.Refused, refused.Outcome);
        Assert.Contains("online", refused.Message, StringComparison.Ordinal);

        await Agents(check).UpdateAsync(spare, new AgentInput { Name = "Spare PC", IsActive = false }, CancellationToken.None);
        Assert.Equal(AgentDeleteOutcome.Deleted, (await Agents(check).DeleteAsync(spare, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task AWrongTokenAnUnknownAgentAndASwitchedOffAgent_AreAllRefusedTheSameWay()
    {
        Assert.NotNull(await AuthenticateAsync(MainToken));
        var key = AgentTokens.KeyOf(MainToken)!;

        Assert.Null(await AuthenticateAsync(null));
        Assert.Null(await AuthenticateAsync("not a token"));
        Assert.Null(await AuthenticateAsync($"rbm_{key}_{new string('0', 64)}"));
        Assert.Null(await AuthenticateAsync($"rbm_{new string('0', 12)}_{new string('0', 64)}"));

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.AttendanceAgents.Single(a => a.AgentKey == key).IsActive = false;
            db.SaveChanges();
        }

        Assert.Null(await AuthenticateAsync(MainToken));
    }

    [Fact]
    public async Task AnAgentIsTold_OnlyOfItsOwnDevices_ByTheConnectionTheyNameAndTheDriverOfTheConnector()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        using var db = _database.CreateContext(TestDatabase.TenantA);

        var config = await Gateway(db).GetConfigAsync(agent, "10.0.0.5", CancellationToken.None);

        var device = Assert.Single(config.Devices);
        Assert.Equal((_frontDoorId, "ZK-1", "zkteco", "192.168.1.201", 4370, "Asia/Beirut"), (device.DeviceId, device.ExternalDeviceId, device.DriverKey, device.Host, device.Port, device.TimeZoneId));
        Assert.Equal(AgentProtocol.MaxPunchesPerRequest, config.MaxPunchesPerRequest);
        Assert.Equal("10.0.0.5", db.AttendanceAgents.Single(a => a.Id == agent.Id).LastRemoteAddress);
        Assert.NotNull(db.AttendanceAgents.Single(a => a.Id == agent.Id).LastSeenAt);
    }

    [Fact]
    public async Task TheAgentIsTold_HowLongItRemembersADevicesPunches_TwoYearsUnlessTheDeviceSaysOtherwise()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(730, (await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).Devices.Single().PunchMemoryDays);
            db.AttendanceDevices.Single(d => d.Id == _frontDoorId).PunchMemoryDays = 0;
            db.SaveChanges();
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(0, (await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).Devices.Single().PunchMemoryDays);
        }
    }

    [Fact]
    public async Task ADeviceWithNoAddress_ASwitchedOffConnectionAndAPausedIntegration_AreNotHandedOut()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.AttendanceDevices.Single(d => d.Id == _frontDoorId).Host = string.Empty;
            db.SaveChanges();
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Empty((await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).Devices);
            db.AttendanceDevices.Single(d => d.Id == _frontDoorId).Host = "192.168.1.201";
            db.AttendanceConnections.Single(c => c.IntegrationId == _integrationId && c.IsDefault).IsActive = false;
            db.SaveChanges();
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Empty((await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).Devices);
            db.AttendanceConnections.Single(c => c.IntegrationId == _integrationId && c.IsDefault).IsActive = true;
            db.AttendanceIntegrations.Single(i => i.Id == _integrationId).Status = AttendanceIntegrationStatus.Paused;
            db.SaveChanges();
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Empty((await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).Devices);
        }
    }

    [Fact]
    public async Task AHeartbeat_SetsTheStateOfItsOwnDevices_InFixedWords_AndLeavesOtherAgentsDevicesAlone()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            await Gateway(db).RecordHeartbeatAsync(
                agent,
                new AgentHeartbeatRequest
                {
                    AgentVersion = "1.2.3",
                    MachineName = "OFFICE-PC",
                    Devices =
                    [
                        new AgentDeviceStatus { DeviceId = _frontDoorId, State = AgentProtocol.Connected, Firmware = "Ver 6.60 Apr 28 2019" },
                        new AgentDeviceStatus { DeviceId = _otherAgentsDeviceId, State = AgentProtocol.Connected },
                    ],
                },
                null,
                CancellationToken.None);
        }

        using (var check = _database.CreateContext(TestDatabase.TenantA))
        {
            var door = check.AttendanceDevices.Single(d => d.Id == _frontDoorId);
            Assert.Equal((DeviceConnectionState.Connected, string.Empty, "Ver 6.60 Apr 28 2019"), (door.ConnectionState, door.LastError, door.SoftwareVersion));
            Assert.NotNull(door.LastSeenAt);
            Assert.Equal(DeviceConnectionState.Unknown, check.AttendanceDevices.Single(d => d.Id == _otherAgentsDeviceId).ConnectionState);
            var row = check.AttendanceAgents.Single(a => a.Id == agent.Id);
            Assert.Equal(("1.2.3", "OFFICE-PC"), (row.AgentVersion, row.MachineName));
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            await Gateway(db).RecordHeartbeatAsync(
                agent,
                new AgentHeartbeatRequest { Devices = [new AgentDeviceStatus { DeviceId = _frontDoorId, State = AgentProtocol.Unreachable, ErrorCode = "Timeout" }] },
                null,
                CancellationToken.None);
        }

        using var after = _database.CreateContext(TestDatabase.TenantA);
        var unreachable = after.AttendanceDevices.Single(d => d.Id == _frontDoorId);
        Assert.Equal(DeviceConnectionState.Unreachable, unreachable.ConnectionState);
        Assert.Equal("The machine did not answer in time.", unreachable.LastError);
    }

    [Fact]
    public async Task PunchesAreStoredAsRawTransactions_AndTheDeviceRecordsWhenAndHowManyWereTaken()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        var batch = new AgentPunchBatch
        {
            DeviceId = _frontDoorId,
            ExtractedAt = DateTimeOffset.UtcNow,
            Punches =
            [
                new AgentPunch { TransactionId = "ZK-1:101", EmployeeId = "7", Timestamp = "2026-12-07T08:01:00", Type = "IN" },
                new AgentPunch { TransactionId = "ZK-1:102", EmployeeId = "7", Timestamp = "2026-12-07T17:03:00", Type = "OUT" },
                new AgentPunch { TransactionId = "ZK-1:103", EmployeeId = "9", Timestamp = "2026-12-07T08:10:00" },
            ],
        };

        AgentPunchReceipt receipt;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            receipt = await Gateway(db).ReceivePunchesAsync(agent, batch, null, CancellationToken.None);
        }

        Assert.Equal(AgentPunchOutcome.Accepted, receipt.Outcome);
        Assert.Equal(3, receipt.Result!.RecordsIngested);

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var rows = check.RawAttendanceTransactions.OrderBy(r => r.Id).ToList();
        Assert.Equal(["ZK-1:101", "ZK-1:102", "ZK-1:103"], rows.Select(r => r.ExternalTransactionId));
        Assert.All(rows, r => Assert.Equal(("zkteco", "ZK-1", _frontDoorId), (r.SourceSystem, r.DeviceExternalId, r.DeviceId)));
        Assert.All(rows, r => Assert.Equal(RawTransactionProcessingStatus.Pending, r.ProcessingStatus));

        // The 08:01 local time is 06:01 UTC in Beirut's winter time: the device's own zone reads a time with no offset.
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 6, 1, 0, TimeSpan.Zero), rows[0].TransactionTimestampParsed);

        var device = check.AttendanceDevices.Single(d => d.Id == _frontDoorId);
        Assert.Equal((3, 3L, DeviceConnectionState.Connected), (device.LastExtractionCount, device.TotalExtractedCount, device.ConnectionState));
        Assert.NotNull(device.LastExtractionAt);
        var integration = check.AttendanceIntegrations.Single(i => i.Id == _integrationId);
        Assert.Equal(AttendanceIntegrationHealth.Healthy, integration.HealthStatus);
        Assert.NotNull(integration.LastSuccessfulSyncAt);
        Assert.Equal(AttendanceBatchType.Webhook, check.AttendanceProcessingBatches.Single().BatchType);
    }

    [Fact]
    public async Task IdenticalPunches_AreAllStoredAsRawTransactions_NoneIsDroppedAtIngestion()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        var batch = new AgentPunchBatch
        {
            DeviceId = _frontDoorId,
            ExtractedAt = DateTimeOffset.UtcNow,
            Punches =
            [
                new AgentPunch { TransactionId = "7-20261213080000-IN", EmployeeId = "7", Timestamp = "2026-12-13T08:00:00", Type = "IN" },
                new AgentPunch { TransactionId = "7-20261213080000-IN#2", EmployeeId = "7", Timestamp = "2026-12-13T08:00:00", Type = "IN" },
                new AgentPunch { TransactionId = "7-20261213180000-OUT", EmployeeId = "7", Timestamp = "2026-12-13T18:00:00", Type = "OUT" },
                new AgentPunch { TransactionId = "7-20261213180000-OUT#2", EmployeeId = "7", Timestamp = "2026-12-13T18:00:00", Type = "OUT" },
            ],
        };

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(4, (await Gateway(db).ReceivePunchesAsync(agent, batch, null, CancellationToken.None)).Result!.RecordsIngested);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal(4, check.RawAttendanceTransactions.Count());
        Assert.Equal(4, check.RawAttendanceTransactions.Select(r => r.ExternalTransactionId).Distinct().Count());
    }

    [Fact]
    public async Task TheTotalGrowsWithEveryExtraction_AndTheLastCountIsTheLastOnes()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        foreach (var count in new[] { 3, 2 })
        {
            using var db = _database.CreateContext(TestDatabase.TenantA);
            await Gateway(db).ReceivePunchesAsync(agent, Batch(_frontDoorId, count), null, CancellationToken.None);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var device = check.AttendanceDevices.Single(d => d.Id == _frontDoorId);
        Assert.Equal((2, 5L), (device.LastExtractionCount, device.TotalExtractedCount));
        Assert.Equal(5, check.RawAttendanceTransactions.Count());
    }

    [Fact]
    public async Task ADeviceOfAnotherAgent_AnUnknownDevice_ATooBigBatch_AndAnEmptyOne_AreHandledWithoutTouchingTheStatistics()
    {
        var agent = (await AuthenticateAsync(MainToken))!;

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(AgentPunchOutcome.UnknownDevice, (await Gateway(db).ReceivePunchesAsync(agent, Batch(_otherAgentsDeviceId, 1), null, CancellationToken.None)).Outcome);
            Assert.Equal(AgentPunchOutcome.UnknownDevice, (await Gateway(db).ReceivePunchesAsync(agent, Batch(9999, 1), null, CancellationToken.None)).Outcome);
            Assert.Equal(AgentPunchOutcome.Rejected, (await Gateway(db).ReceivePunchesAsync(agent, Batch(_frontDoorId, AgentProtocol.MaxPunchesPerRequest + 1), null, CancellationToken.None)).Outcome);
            Assert.Equal(AgentPunchOutcome.Accepted, (await Gateway(db).ReceivePunchesAsync(agent, Batch(_frontDoorId, 0), null, CancellationToken.None)).Outcome);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Empty(check.RawAttendanceTransactions);
        Assert.Empty(check.AttendanceProcessingBatches);
        Assert.All(check.AttendanceDevices, d => Assert.Equal((0, 0L, null), (d.LastExtractionCount, d.TotalExtractedCount, d.LastExtractionAt)));
    }

    [Fact]
    public async Task AUnreadableTimestamp_IsStoredAsAFailedRow_AndStillCountsAsTakenFromTheMachine()
    {
        var agent = (await AuthenticateAsync(MainToken))!;
        var batch = new AgentPunchBatch
        {
            DeviceId = _frontDoorId,
            Punches =
            [
                new AgentPunch { TransactionId = "a", EmployeeId = "7", Timestamp = "2026-12-07T08:01:00", Type = "IN" },
                new AgentPunch { TransactionId = "b", EmployeeId = "7", Timestamp = "yesterday-ish", Type = "OUT" },
            ],
        };

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var receipt = await Gateway(db).ReceivePunchesAsync(agent, batch, null, CancellationToken.None);
            Assert.Equal((2, 1), (receipt.Result!.RecordsIngested, receipt.Result.RecordsFailed));
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal(RawTransactionProcessingStatus.Failed, check.RawAttendanceTransactions.Single(r => r.ExternalTransactionId == "b").ProcessingStatus);
        Assert.Equal(2L, check.AttendanceDevices.Single(d => d.Id == _frontDoorId).TotalExtractedCount);
    }

    [Fact]
    public async Task TheDevicesListSaysWhichAgentReadsEachDevice()
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        var service = new AttendanceIntegrationService(db, _database.CreateCatalogReader(), null!, new AttendanceAuditTrail(db, new TestUser(7), TimeProvider.System), new ServiceCollection().BuildServiceProvider());

        var devices = await service.ListAllDevicesAsync(CancellationToken.None);

        Assert.Equal(("Office PC", "Warehouse PC"), (devices.Single(d => d.Id == _frontDoorId).AgentName, devices.Single(d => d.Id == _otherAgentsDeviceId).AgentName));
        Assert.Equal(("192.168.1.201", 4370, "Unknown"), (devices.Single(d => d.Id == _frontDoorId).Host, devices.Single(d => d.Id == _frontDoorId).Port, devices.Single(d => d.Id == _frontDoorId).ConnectionState));
    }

    [Fact]
    public async Task SyncNow_NeedsAnOnlineAgent_WaitsForItsReport_AndOnlyOneAtATime()
    {
        var agentId = AgentId("Office PC");

        // Never seen: it cannot hear the request.
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var refused = await Agents(db).RequestSyncAsync(agentId, CancellationToken.None);
            Assert.Equal(AgentSyncOutcome.Refused, refused.Outcome);
            Assert.Contains("not online", refused.Message, StringComparison.Ordinal);
        }

        var agent = (await AuthenticateAsync(MainToken))!;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Null((await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).SyncRequest);
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.Equal(AgentSyncOutcome.Requested, (await Agents(db).RequestSyncAsync(agentId, CancellationToken.None)).Outcome);
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var again = await Agents(db).RequestSyncAsync(agentId, CancellationToken.None);
            Assert.Equal(AgentSyncOutcome.Refused, again.Outcome);
            Assert.Contains("already waiting", again.Message, StringComparison.Ordinal);
            Assert.True((await Agents(db).GetAsync(agentId, CancellationToken.None))!.SyncPending);
        }

        // The request rides on the configuration the agent asks for; the agent reports it done with its heartbeat.
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            var request = (await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None)).SyncRequest!;
            Assert.Equal(1, request.Id);
            Assert.Equal("employee:7", request.RequestedBy);
            await Gateway(db).RecordHeartbeatAsync(
                agent,
                new AgentHeartbeatRequest { Platform = "linux-arm64", NextExtractionAt = DateTimeOffset.UtcNow.AddMinutes(1), SyncReport = new AgentSyncReport { RequestId = 1, CompletedAt = DateTimeOffset.Now, Summary = "Looked at 1 machine." } },
                null,
                CancellationToken.None);
        }

        using var check = _database.CreateContext(TestDatabase.TenantA);
        var item = (await Agents(check).GetAsync(agentId, CancellationToken.None))!;
        Assert.False(item.SyncPending);
        Assert.Equal(("Looked at 1 machine.", "linux-arm64"), (item.LastSyncSummary, item.Platform));
        Assert.NotNull(item.NextExtractionAt);
        Assert.Null((await Gateway(check).GetConfigAsync(agent, null, CancellationToken.None)).SyncRequest);
        Assert.Equal(2, check.AttendanceAuditLogs.Where(a => a.Action == AttendanceAuditActions.AgentChanged).AsEnumerable().Count(a => a.Details!.Contains("Sync now", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AReportForAnOlderRequest_OrARepeat_ChangesNothing_AndASwitchedOffAgentCannotBeAsked()
    {
        var agentId = AgentId("Office PC");
        var agent = (await AuthenticateAsync(MainToken))!;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            await Gateway(db).GetConfigAsync(agent, null, CancellationToken.None);
            await Agents(db).RequestSyncAsync(agentId, CancellationToken.None);
            await Gateway(db).RecordHeartbeatAsync(agent, new AgentHeartbeatRequest { SyncReport = new AgentSyncReport { RequestId = 5, CompletedAt = DateTimeOffset.Now, Summary = "wrong request" } }, null, CancellationToken.None);
        }

        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            Assert.True((await Agents(db).GetAsync(agentId, CancellationToken.None))!.SyncPending);
            await Agents(db).UpdateAsync(agentId, new AgentInput { Name = "Office PC", IsActive = false }, CancellationToken.None);
            Assert.Equal(AgentSyncOutcome.Refused, (await Agents(db).RequestSyncAsync(agentId, CancellationToken.None)).Outcome);
            Assert.Equal(AgentSyncOutcome.NotFound, (await Agents(db).RequestSyncAsync(9999, CancellationToken.None)).Outcome);
        }
    }

    private static AgentPunchBatch Batch(int deviceId, int count) => new()
    {
        DeviceId = deviceId,
        ExtractedAt = DateTimeOffset.UtcNow,
        Punches = Enumerable.Range(1, count)
            .Select(i => new AgentPunch { TransactionId = Guid.NewGuid().ToString("N"), EmployeeId = "7", Timestamp = $"2026-12-07T08:{i % 60:00}:00", Type = "IN" })
            .ToList(),
    };

    private AttendanceAgentService Agents(RobeemDbContext db) =>
        new(db, new AttendanceAuditTrail(db, new TestUser(7), TimeProvider.System), new TestUser(7), TimeProvider.System, NullLogger<AttendanceAgentService>.Instance);

    private AgentGateway Gateway(RobeemDbContext db) =>
        new(
            db,
            new IngestionService(db, _database.CreateCatalogReader(), new RawPayloadSanitizer(Options.Create(new RawPayloadSanitizerOptions())), _adapters),
            TimeProvider.System,
            new AttendanceAuditTrail(db, new TestUser(7), TimeProvider.System),
            NullLogger<AgentGateway>.Instance);

    private async Task<AgentIdentity?> AuthenticateAsync(string? token)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return await Gateway(db).AuthenticateAsync(token, CancellationToken.None);
    }

    private int AgentId(string name)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return db.AttendanceAgents.Single(a => a.Name == name).Id;
    }

    private string AgentKeyOf(string name)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return db.AttendanceAgents.Single(a => a.Name == name).AgentKey;
    }

    private (string Key, string Token) NewAgent(string name)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        var service = Agents(db);
        var id = service.CreateAsync(new AgentInput { Name = name }, CancellationToken.None).GetAwaiter().GetResult().Id!.Value;
        var credentials = service.IssueTokenAsync(id, CancellationToken.None).GetAwaiter().GetResult()!;
        return (credentials.AgentKey, credentials.Token);
    }
}
