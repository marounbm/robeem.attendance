namespace robeem.Contracts.Attendance.Agent;

/// <summary>
/// The contract between an office agent and the Api: routes, the largest body, and the words the agent uses for what went wrong with
/// a device. The agent references only this project, so both sides read the same constants.
/// </summary>
public static class AgentProtocol
{
    /// <summary>
    /// How many days of a machine's punches an agent looks back over and remembers, unless the device says otherwise: a punch older than this
    /// is not taken. A punch the agent has already taken is never taken again within it, whatever its date.
    /// </summary>
    public const int DefaultPunchMemoryDays = 730;

    /// <summary>The shortest memory a device may be given (0 means no limit): a shorter one would drop a late upload without anyone noticing.</summary>
    public const int MinPunchMemoryDays = 30;

    /// <summary>The longest memory a device may be given.</summary>
    public const int MaxPunchMemoryDays = 3650;

    /// <summary>The route of the agent's endpoints; the tenant id follows.</summary>
    public const string RoutePrefix = "api/agent";

    public const string ConfigPath = "config";

    public const string HeartbeatPath = "heartbeat";

    public const string PunchesPath = "punches";

    /// <summary>The route of an exported file an agent found in a watched folder: <c>files/{deviceId}?name=</c>, the file's bytes as the body.</summary>
    public const string FilesPath = "files";

    /// <summary>The largest file an agent sends, the same as a person's upload. A larger one is set aside on the agent's computer.</summary>
    public const int MaxFileBytes = 10 * 1024 * 1024;

    /// <summary>The driver key of a folder an agent watches for exported files: its device's address is the folder's path on the agent's computer.</summary>
    public const string FolderDriver = "folder";

    /// <summary>The largest body the Api accepts from an agent, apart from a file.</summary>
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
    public static readonly IReadOnlyList<string> ErrorCodes = ["Refused", "Timeout", "Unauthorized", "Protocol", "FolderNotFound", "FolderAccessDenied", "Other"];
}
