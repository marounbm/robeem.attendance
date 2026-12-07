namespace robeem.Contracts.Attendance.Agent;

/// <summary>What an agent is told to do: how often, and which machines to read.</summary>
public sealed class AgentConfigResponse
{
    /// <summary>Gets how often the agent reads its devices, in seconds.</summary>
    public int PollIntervalSeconds { get; init; } = 60;

    /// <summary>Gets how often the agent tells the server it is alive, in seconds.</summary>
    public int HeartbeatIntervalSeconds { get; init; } = 30;

    /// <summary>Gets the most punches to send in one request.</summary>
    public int MaxPunchesPerRequest { get; init; } = AgentProtocol.MaxPunchesPerRequest;

    public IReadOnlyList<AgentDeviceAssignment> Devices { get; init; } = [];
}
