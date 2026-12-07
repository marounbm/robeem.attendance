namespace robeem.Contracts.Attendance.Agent;

/// <summary>An office agent as the Agents screen lists it.</summary>
public sealed class AgentItem
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the public id of the agent: what a connection's <c>agentId</c> setting holds.</summary>
    public string AgentKey { get; init; } = string.Empty;

    public bool IsActive { get; init; }

    /// <summary>Gets whether the agent has called the server recently (three heartbeat intervals).</summary>
    public bool Online { get; init; }

    public DateTime? LastSeenAt { get; init; }

    public string AgentVersion { get; init; } = string.Empty;

    public string MachineName { get; init; } = string.Empty;

    /// <summary>Gets how many active devices the agent reads.</summary>
    public int DeviceCount { get; init; }

    /// <summary>Gets when the current token was issued; null when no package has been downloaded yet.</summary>
    public DateTime? TokenIssuedAt { get; init; }
}
