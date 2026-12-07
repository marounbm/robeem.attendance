namespace robeem.Contracts.Attendance.Agent;

/// <summary>The agent saying it is alive, and what it found on each of its machines.</summary>
public sealed class AgentHeartbeatRequest
{
    public string AgentVersion { get; init; } = string.Empty;

    public string MachineName { get; init; } = string.Empty;

    public IReadOnlyList<AgentDeviceStatus> Devices { get; init; } = [];
}
