namespace robeem.Application.Attendance;

/// <summary>A device an agent reads, with the connector that says which driver speaks to it.</summary>
public sealed record AgentAssignment(
    string AgentKey,
    int DeviceId,
    string ExternalDeviceId,
    string Name,
    int IntegrationId,
    int? ConnectionId,
    string ConnectorKey,
    string Host,
    int? Port,
    string TimeZoneId,
    int PunchMemoryDays);
