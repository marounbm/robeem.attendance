using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Status;

/// <summary>What the local status page shows, and what <c>/status.json</c> answers.</summary>
public sealed class AgentStatus
{
    public string Agent { get; init; } = string.Empty;

    /// <summary>Gets the agent's key, which tells agents of one computer apart.</summary>
    public string AgentKey { get; init; } = string.Empty;

    /// <summary>Gets the key of the additional instance this is; empty for the default agent.</summary>
    public string Instance { get; init; } = string.Empty;

    /// <summary>Gets the port this status page is served on.</summary>
    public int StatusPort { get; init; }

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

    /// <summary>Gets the folder the log files are in (see <c>/logs</c>).</summary>
    public string LogFolder { get; init; } = string.Empty;

    /// <summary>Gets what the last <i>Connect now</i> pressed on this page came to; null when none was pressed since the agent started.</summary>
    public ConnectionAttempt? LastConnection { get; init; }

    /// <summary>Gets a value indicating whether a sync is running now (pressed on this page, or asked for by the server).</summary>
    public bool SyncRunning { get; init; }

    /// <summary>Gets what the last <i>Sync now</i> pressed on this page did, and when; null when none was pressed since the agent started.</summary>
    public AgentSyncReport? LastLocalSync { get; init; }

    public IReadOnlyList<DeviceStatusRow> Devices { get; init; } = [];
}
