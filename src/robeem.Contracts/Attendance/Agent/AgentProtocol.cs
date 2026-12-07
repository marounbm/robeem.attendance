namespace robeem.Contracts.Attendance.Agent;

/// <summary>
/// The contract between an office agent and the Api: routes, the largest body, and the words the agent uses for what went wrong with
/// a device. The agent references only this project, so both sides read the same constants.
/// </summary>
public static class AgentProtocol
{
    /// <summary>The route of the agent's endpoints; the tenant id follows.</summary>
    public const string RoutePrefix = "api/agent";

    public const string ConfigPath = "config";

    public const string HeartbeatPath = "heartbeat";

    public const string PunchesPath = "punches";

    /// <summary>The largest body the Api accepts from an agent.</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>The most punches an agent puts in one request, so a body stays well inside <see cref="MaxBodyBytes"/>.</summary>
    public const int MaxPunchesPerRequest = 2000;

    /// <summary>The prefix of every agent token: <c>rbm_{agentKey}_{secret}</c>.</summary>
    public const string TokenPrefix = "rbm_";

    /// <summary>The state an agent reports for a device it reached.</summary>
    public const string Connected = "Connected";

    /// <summary>The state an agent reports for a device it could not reach or read.</summary>
    public const string Unreachable = "Unreachable";

    /// <summary>The reasons an agent may give for an unreachable device. Nothing else is stored: the server maps each to its own words.</summary>
    public static readonly IReadOnlyList<string> ErrorCodes = ["Refused", "Timeout", "Unauthorized", "Protocol", "Other"];
}
