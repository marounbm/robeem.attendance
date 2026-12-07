namespace robeem.Application.Attendance;

/// <summary>What an agent does on its own, and how long without a call it is taken to be offline.</summary>
public static class AgentDefaults
{
    public const int PollIntervalSeconds = 60;

    public const int HeartbeatIntervalSeconds = 30;

    /// <summary>An agent is online while its last call is no older than three heartbeats.</summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(3 * HeartbeatIntervalSeconds);
}
