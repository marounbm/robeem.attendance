namespace robeem.Contracts.Attendance.Agent;

/// <summary>What the agent did about an <see cref="AgentSyncRequest"/>, sent with its next heartbeat.</summary>
public sealed class AgentSyncReport
{
    public int RequestId { get; init; }

    public DateTimeOffset CompletedAt { get; init; }

    /// <summary>Gets what was taken and sent, in one sentence (no file names, no token).</summary>
    public string Summary { get; init; } = string.Empty;
}
