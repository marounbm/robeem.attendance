using robeem.Contracts.Attendance.Agent;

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

    /// <summary>Gets when the agent will next read its machines and folders.</summary>
    public DateTimeOffset? NextExtractionAt { get; init; }

    /// <summary>Gets what the last <i>Sync now</i> from the server did, and when; null when none was asked for since the agent was installed.</summary>
    public AgentSyncReport? LastSyncNow { get; init; }

    public IReadOnlyList<DeviceStatusRow> Devices { get; init; } = [];
}
