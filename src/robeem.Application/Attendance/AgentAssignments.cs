using Microsoft.EntityFrameworkCore;
using robeem.Application.Persistence;
using robeem.DataModel;

namespace robeem.Application.Attendance;

/// <summary>
/// Which devices an agent reads. A device is read by the agent its connection names: a connection with the device SDK transport has the
/// <c>agentId</c> setting, which is an agent's key. The connection is the device's own, else its integration's default.
/// </summary>
public static class AgentAssignments
{
    public const string AgentIdSetting = "agentId";

    /// <summary>Every active device whose active device-SDK connection names an agent, in an active integration.</summary>
    public static async Task<IReadOnlyList<AgentAssignment>> LoadAsync(IRobeemDbContext db, CancellationToken cancellationToken)
    {
        var connections = (await db.AttendanceConnections.AsNoTracking()
                .Where(c => c.IsActive && c.Transport == AttendanceTransport.DeviceSdk && c.Integration!.Status == AttendanceIntegrationStatus.Active)
                .Select(c => new { c.Id, c.IntegrationId, c.IsDefault, c.Settings, ConnectorKey = c.Integration!.ConnectorKey })
                .ToListAsync(cancellationToken))
            .Select(c => new
            {
                c.Id,
                c.IntegrationId,
                c.IsDefault,
                c.ConnectorKey,
                AgentKey = ConnectionSettingsValidator.Parse(c.Settings).GetValueOrDefault(AgentIdSetting, string.Empty).Trim(),
            })
            .Where(c => c.AgentKey.Length > 0)
            .ToList();
        if (connections.Count == 0)
        {
            return [];
        }

        var byId = connections.ToDictionary(c => c.Id);
        var defaults = connections.Where(c => c.IsDefault).ToDictionary(c => c.IntegrationId);
        var integrationIds = connections.Select(c => c.IntegrationId).Distinct().ToList();
        var devices = await db.AttendanceDevices.AsNoTracking()
            .Where(d => integrationIds.Contains(d.IntegrationId))
            .OrderBy(d => d.Id)
            .Select(d => new { d.Id, d.ExternalDeviceId, d.Name, d.IntegrationId, d.ConnectionId, d.Host, d.Port, d.TimeZoneId, d.PunchMemoryDays })
            .ToListAsync(cancellationToken);

        var assignments = new List<AgentAssignment>();
        foreach (var d in devices)
        {
            var connection = d.ConnectionId is { } named
                ? byId.GetValueOrDefault(named)
                : defaults.GetValueOrDefault(d.IntegrationId);
            if (connection is not null)
            {
                assignments.Add(new AgentAssignment(connection.AgentKey, d.Id, d.ExternalDeviceId, d.Name, d.IntegrationId, connection.Id, connection.ConnectorKey, d.Host, d.Port, d.TimeZoneId, d.PunchMemoryDays));
            }
        }

        return assignments;
    }
}
