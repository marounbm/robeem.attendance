using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using robeem.Application.Persistence;
using robeem.Contracts.Attendance;
using robeem.Contracts.Attendance.Agent;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class AgentGateway : IAgentGateway
{
    private readonly IRobeemDbContext _db;
    private readonly IIngestionService _ingestion;
    private readonly TimeProvider _clock;
    private readonly IAttendanceAuditTrail _audit;
    private readonly ILogger<AgentGateway> _logger;

    public AgentGateway(IRobeemDbContext db, IIngestionService ingestion, TimeProvider clock, IAttendanceAuditTrail audit, ILogger<AgentGateway> logger)
    {
        _db = db;
        _ingestion = ingestion;
        _clock = clock;
        _audit = audit;
        _logger = logger;
    }

    public async Task<AgentIdentity?> AuthenticateAsync(string? token, CancellationToken cancellationToken)
    {
        var key = AgentTokens.KeyOf(token);
        var agent = key is null
            ? null
            : await _db.AttendanceAgents.AsNoTracking().SingleOrDefaultAsync(a => a.AgentKey == key, cancellationToken);

        // The token is always compared, whatever else is wrong, so the answer takes as long and says no more.
        var proven = AgentTokens.Matches(agent?.TokenHash, token ?? string.Empty);
        return agent is { IsActive: true } && proven ? new AgentIdentity(agent.Id, agent.AgentKey, agent.Name) : null;
    }

    public async Task<AgentConfigResponse> GetConfigAsync(AgentIdentity agent, string? remoteAddress, CancellationToken cancellationToken)
    {
        await TouchAsync(agent, remoteAddress, null, null, cancellationToken);
        var sync = await _db.AttendanceAgents.AsNoTracking()
            .Where(a => a.Id == agent.Id && a.SyncRequestId > a.SyncCompletedId)
            .Select(a => new { a.SyncRequestId, a.SyncRequestedAt, a.SyncRequestedBy })
            .SingleOrDefaultAsync(cancellationToken);
        var devices = (await AgentAssignments.LoadAsync(_db, cancellationToken))
            .Where(a => a.AgentKey == agent.AgentKey)
            .Select(a => new AgentDeviceAssignment
            {
                DeviceId = a.DeviceId,
                ExternalDeviceId = a.ExternalDeviceId,
                Name = a.Name,
                DriverKey = AgentConnectors.DriverOf(a.ConnectorKey, a.Host) ?? string.Empty,
                Host = a.Host,
                Port = a.Port,
                TimeZoneId = a.TimeZoneId,
                PunchMemoryDays = a.PunchMemoryDays,
            })
            .Where(a => a.DriverKey.Length > 0 && a.Host.Length > 0)
            .ToList();

        return new AgentConfigResponse
        {
            PollIntervalSeconds = AgentDefaults.PollIntervalSeconds,
            HeartbeatIntervalSeconds = AgentDefaults.HeartbeatIntervalSeconds,
            MaxPunchesPerRequest = AgentProtocol.MaxPunchesPerRequest,
            Devices = devices,
            SyncRequest = sync is null
                ? null
                : new AgentSyncRequest
                {
                    Id = sync.SyncRequestId,
                    RequestedAt = sync.SyncRequestedAt is { } at ? new DateTimeOffset(at, _clock.GetLocalNow().Offset) : default,
                    RequestedBy = sync.SyncRequestedBy,
                },
        };
    }

    public async Task RecordHeartbeatAsync(AgentIdentity agent, AgentHeartbeatRequest request, string? remoteAddress, CancellationToken cancellationToken)
    {
        await TouchAsync(agent, remoteAddress, request.AgentVersion, request.MachineName, cancellationToken, save: false);
        await RecordAgentDetailsAsync(agent, request, cancellationToken);

        // Only what the agent's own devices are told: a device of another agent, or of none, is not touched.
        var owned = (await AgentAssignments.LoadAsync(_db, cancellationToken)).Where(a => a.AgentKey == agent.AgentKey).Select(a => a.DeviceId).ToHashSet();
        var reported = (request.Devices ?? []).Where(s => owned.Contains(s.DeviceId)).GroupBy(s => s.DeviceId).ToDictionary(g => g.Key, g => g.Last());
        if (reported.Count > 0)
        {
            var now = _clock.GetLocalNow().DateTime;
            var devices = await _db.AttendanceDevices.Where(d => reported.Keys.Contains(d.Id)).ToListAsync(cancellationToken);
            foreach (var device in devices)
            {
                var status = reported[device.Id];
                if (string.Equals(status.State, AgentProtocol.Connected, StringComparison.OrdinalIgnoreCase))
                {
                    device.ConnectionState = DeviceConnectionState.Connected;
                    device.LastError = string.Empty;
                    device.LastSeenAt = now;
                    if (!string.IsNullOrWhiteSpace(status.Firmware))
                    {
                        device.SoftwareVersion = Truncate(status.Firmware.Trim(), 100);
                    }
                }
                else
                {
                    device.ConnectionState = DeviceConnectionState.Unreachable;
                    device.LastError = ErrorText(status.ErrorCode);
                }
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<AgentPunchReceipt> ReceivePunchesAsync(AgentIdentity agent, AgentPunchBatch batch, string? remoteAddress, CancellationToken cancellationToken)
    {
        await TouchAsync(agent, remoteAddress, null, null, cancellationToken);
        var assignment = (await AgentAssignments.LoadAsync(_db, cancellationToken))
            .FirstOrDefault(a => a.AgentKey == agent.AgentKey && a.DeviceId == batch.DeviceId);
        if (assignment is null)
        {
            return new AgentPunchReceipt(AgentPunchOutcome.UnknownDevice);
        }

        var punches = batch.Punches ?? [];
        if (punches.Count > AgentProtocol.MaxPunchesPerRequest)
        {
            return new AgentPunchReceipt(AgentPunchOutcome.Rejected, Message: $"At most {AgentProtocol.MaxPunchesPerRequest} punches can be sent in one request.");
        }

        if (punches.Count == 0)
        {
            return new AgentPunchReceipt(AgentPunchOutcome.Accepted, new AttendanceIngestionResult { Status = nameof(AttendanceBatchStatus.Succeeded) });
        }

        // The agent's punches are read as the generic webhook's events: the same allowlisted fields, the same raw storage, the same batch.
        var events = punches.Select(p => new Dictionary<string, string?>
        {
            ["transactionId"] = p.TransactionId,
            ["employeeId"] = p.EmployeeId,
            ["deviceId"] = assignment.ExternalDeviceId,
            ["timestamp"] = p.Timestamp,
            ["type"] = p.Type,
        });
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { events }), cancellationToken);
            var result = await _ingestion.IngestWebhookPayloadAsync(assignment.IntegrationId, assignment.ConnectionId, path, cancellationToken);
            if (result is null || result.Status == nameof(AttendanceBatchStatus.Failed))
            {
                return new AgentPunchReceipt(AgentPunchOutcome.Rejected, result, result?.ErrorSummary);
            }

            // What was taken from the machine, and when; only after the punches are stored. The integration is healthy: its agent just delivered.
            var now = _clock.GetLocalNow().DateTime;
            var device = await _db.AttendanceDevices.SingleAsync(d => d.Id == assignment.DeviceId, cancellationToken);
            device.LastExtractionAt = now;
            device.LastExtractionCount = punches.Count;
            device.TotalExtractedCount += punches.Count;
            device.LastSeenAt = now;
            device.ConnectionState = DeviceConnectionState.Connected;
            device.LastError = string.Empty;
            var integration = await _db.AttendanceIntegrations.SingleAsync(i => i.Id == assignment.IntegrationId, cancellationToken);
            integration.LastSuccessfulSyncAt = now;
            integration.HealthStatus = AttendanceIntegrationHealth.Healthy;
            await _db.SaveChangesAsync(cancellationToken);
            return new AgentPunchReceipt(AgentPunchOutcome.Accepted, result);
        }
        finally
        {
            File.Delete(path);
        }
    }

    public async Task<AgentFileReceipt> ReceiveFileAsync(AgentIdentity agent, int deviceId, string fileName, string filePath, string? remoteAddress, CancellationToken cancellationToken)
    {
        await TouchAsync(agent, remoteAddress, null, null, cancellationToken);

        // Only the folder devices of this agent: a machine, or another agent's folder, is not found.
        var assignment = (await AgentAssignments.LoadAsync(_db, cancellationToken))
            .FirstOrDefault(a => a.AgentKey == agent.AgentKey && a.DeviceId == deviceId && AgentConnectors.DriverOf(a.ConnectorKey, a.Host) == AgentProtocol.FolderDriver);
        if (assignment is null)
        {
            return new AgentFileReceipt(AgentPunchOutcome.UnknownDevice);
        }

        if (new FileInfo(filePath).Length is 0 or > AgentProtocol.MaxFileBytes)
        {
            return new AgentFileReceipt(AgentPunchOutcome.Rejected, Message: $"A file must have content and be at most {AgentProtocol.MaxFileBytes / (1024 * 1024)} MB.");
        }

        var result = await _ingestion.IngestAgentFileAsync(assignment.IntegrationId, assignment.ConnectionId, assignment.DeviceId, filePath, fileName, cancellationToken);
        if (result is null || result.Status == nameof(AttendanceBatchStatus.Failed))
        {
            return new AgentFileReceipt(AgentPunchOutcome.Rejected, result, result?.ErrorSummary ?? "The file could not be read.");
        }

        // What was taken from the folder, and when; only after the file is stored. A file the same bytes of which came before is stored again
        // (raw storage tolerates duplicates) and the normalization leaves the repeated punches out.
        var now = _clock.GetLocalNow().DateTime;
        var device = await _db.AttendanceDevices.SingleAsync(d => d.Id == assignment.DeviceId, cancellationToken);
        device.LastExtractionAt = now;
        device.LastExtractionCount = result.RecordsIngested;
        device.TotalExtractedCount += result.RecordsIngested;
        device.LastSeenAt = now;
        device.ConnectionState = DeviceConnectionState.Connected;
        device.LastError = string.Empty;
        var integration = await _db.AttendanceIntegrations.SingleAsync(i => i.Id == assignment.IntegrationId, cancellationToken);
        integration.LastSuccessfulSyncAt = now;
        integration.HealthStatus = AttendanceIntegrationHealth.Healthy;
        await _db.SaveChangesAsync(cancellationToken);
        return new AgentFileReceipt(AgentPunchOutcome.Accepted, result);
    }

    private static string ErrorText(string? code) => code switch
    {
        "FolderNotFound" => "The folder was not found on the agent's computer.",
        "FolderAccessDenied" => "The agent could not sign in to the shared folder: check the user name and password in devices.local.json on the agent's computer.",
        "Refused" => "The machine refused the connection.",
        "Timeout" => "The machine did not answer in time.",
        "Unauthorized" => "The machine did not accept the communication key.",
        "Protocol" => "The machine's answer could not be read.",
        _ => "The machine could not be read.",
    };

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    private async Task TouchAsync(AgentIdentity identity, string? remoteAddress, string? version, string? machineName, CancellationToken cancellationToken, bool save = true)
    {
        var agent = await _db.AttendanceAgents.SingleAsync(a => a.Id == identity.Id, cancellationToken);
        agent.LastSeenAt = _clock.GetLocalNow().DateTime;
        agent.LastRemoteAddress = Truncate(remoteAddress ?? string.Empty, 64);
        if (!string.IsNullOrWhiteSpace(version))
        {
            agent.AgentVersion = Truncate(version.Trim(), 50);
        }

        if (!string.IsNullOrWhiteSpace(machineName))
        {
            agent.MachineName = Truncate(machineName.Trim(), 100);
        }

        if (save)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    // What the agent says about itself: where it runs, when it reads next, and what it did about a Sync now. TouchAsync has loaded the row.
    private async Task RecordAgentDetailsAsync(AgentIdentity identity, AgentHeartbeatRequest request, CancellationToken cancellationToken)
    {
        var agent = await _db.AttendanceAgents.SingleAsync(a => a.Id == identity.Id, cancellationToken);
        if (!string.IsNullOrWhiteSpace(request.Platform))
        {
            agent.Platform = Truncate(request.Platform.Trim(), 30);
        }

        agent.NextExtractionAt = request.NextExtractionAt;

        // Only the request that is waiting is completed, and only once: a report for an older one, or a repeat, changes nothing.
        if (request.SyncReport is { } report && report.RequestId == agent.SyncRequestId && agent.SyncCompletedId < agent.SyncRequestId)
        {
            var summary = Truncate((report.Summary ?? string.Empty).Trim(), 500);
            agent.SyncCompletedId = report.RequestId;
            agent.SyncCompletedAt = _clock.GetLocalNow().DateTime;
            agent.SyncSummary = summary;
            _audit.Record(AttendanceAuditActions.AgentChanged, nameof(AttendanceAgent), agent.Id, $"Sync now {report.RequestId} finished for agent '{agent.Name}': {summary}");
            _logger.LogInformation("Sync now {RequestId} finished for agent {Agent} ({AgentKey}): {Summary}", report.RequestId, agent.Name, agent.AgentKey, summary);
        }
    }
}
