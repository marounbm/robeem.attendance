namespace robeem.Contracts.Attendance.Agent;

/// <summary>The agent saying it is alive, and what it found on each of its machines.</summary>
public sealed class AgentHeartbeatRequest
{
    public string AgentVersion { get; init; } = string.Empty;

    public string MachineName { get; init; } = string.Empty;

    /// <summary>Gets the runtime the agent runs on, as a .NET runtime identifier such as <c>win-x64</c> or <c>linux-arm64</c>.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>Gets when the agent will next read its machines and folders; null when it has nothing to read.</summary>
    public DateTimeOffset? NextExtractionAt { get; init; }

    /// <summary>Gets what the agent did about a <i>Sync now</i>, once it has done it; null otherwise.</summary>
    public AgentSyncReport? SyncReport { get; init; }

    public IReadOnlyList<AgentDeviceStatus> Devices { get; init; } = [];
}
