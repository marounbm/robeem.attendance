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

    /// <summary>Gets the runtime the agent reported (<c>win-x64</c>, <c>linux-arm64</c>, ...); empty before its first heartbeat.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>Gets when the agent said it will next read its machines; null when unknown. Shown only while the agent is online.</summary>
    public DateTimeOffset? NextExtractionAt { get; init; }

    /// <summary>Gets how many active devices the agent reads.</summary>
    public int DeviceCount { get; init; }

    /// <summary>Gets when the current token was issued; null when no package has been downloaded yet.</summary>
    public DateTime? TokenIssuedAt { get; init; }

    /// <summary>Gets why the agent cannot be deleted (it is online, or a connection names it); empty when it can.</summary>
    public string DeleteBlockedReason { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether a <i>Sync now</i> was asked for and the agent has not reported it done.</summary>
    public bool SyncPending { get; init; }

    public DateTime? SyncRequestedAt { get; init; }

    public string SyncRequestedBy { get; init; } = string.Empty;

    public DateTime? LastSyncAt { get; init; }

    public string LastSyncSummary { get; init; } = string.Empty;
}
