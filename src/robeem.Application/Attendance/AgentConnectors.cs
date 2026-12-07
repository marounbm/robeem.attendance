namespace robeem.Application.Attendance;

/// <summary>
/// How a connector read through an office agent is named: <c>{driver}-agent</c>. The driver is the code in the agent that speaks the
/// machine's protocol, so a new kind of machine is a connector row and one driver, and nothing else (CLAUDE.md §1.9).
/// </summary>
public static class AgentConnectors
{
    public const string KeySuffix = "-agent";

    public static string KeyOf(string driverKey) => driverKey + KeySuffix;

    /// <summary>The agent's driver for a connector key, or null when the connector is not read through an agent.</summary>
    public static string? DriverOf(string connectorKey) =>
        connectorKey.Length > KeySuffix.Length && connectorKey.EndsWith(KeySuffix, StringComparison.Ordinal)
            ? connectorKey[..^KeySuffix.Length]
            : null;
}
