namespace robeem.Contracts.Attendance.Agent;

/// <summary>
/// A person pressed <i>Sync now</i> for the agent. The agent calls out and is never called, so the request waits for its next call to the
/// server and is carried by the configuration it asks for.
/// </summary>
public sealed class AgentSyncRequest
{
    /// <summary>Gets the number of the request. It only grows; an agent handles each number once.</summary>
    public int Id { get; init; }

    public DateTimeOffset RequestedAt { get; init; }

    /// <summary>Gets the name of the person who asked.</summary>
    public string RequestedBy { get; init; } = string.Empty;
}
