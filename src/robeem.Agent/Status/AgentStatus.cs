namespace robeem.Agent.Status;

/// <summary>What the local status page shows, and what <c>/status.json</c> answers.</summary>
public sealed class AgentStatus
{
    public string Agent { get; init; } = string.Empty;

    public string Tenant { get; init; } = string.Empty;

    public string Server { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public DateTimeOffset StartedAt { get; init; }

    public bool ServerReachable { get; init; }

    public DateTimeOffset? LastContactAt { get; init; }

    public string Problem { get; init; } = string.Empty;

    public int PunchesWaiting { get; init; }

    public IReadOnlyList<DeviceStatusRow> Devices { get; init; } = [];
}
