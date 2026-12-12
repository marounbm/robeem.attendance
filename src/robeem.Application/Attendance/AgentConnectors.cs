using robeem.Contracts.Attendance.Agent;

namespace robeem.Application.Attendance;

/// <summary>
/// How a connector read through an office agent is named: <c>{driver}-agent</c>. The driver is the code in the agent that speaks the
/// machine's protocol, so a new kind of machine is a connector row and one driver, and nothing else (CLAUDE.md §1.9).
/// </summary>
public static class AgentConnectors
{
    public const string KeySuffix = "-agent";

    public static string KeyOf(string driverKey) => driverKey + KeySuffix;

    /// <summary>
    /// The agent's driver for a connector key, or null when the connector is not read through an agent. A connector of exported files the
    /// agent finds in a folder is named <c>folder-agent</c> or <c>folder-{software}-agent</c>: the software says which payload format reads
    /// its files, the driver is always <see cref="AgentProtocol.FolderDriver"/>.
    /// </summary>
    public static string? DriverOf(string connectorKey)
    {
        if (connectorKey.Length <= KeySuffix.Length || !connectorKey.EndsWith(KeySuffix, StringComparison.Ordinal))
        {
            return null;
        }

        var driver = connectorKey[..^KeySuffix.Length];
        return driver == AgentProtocol.FolderDriver || driver.StartsWith(AgentProtocol.FolderDriver + "-", StringComparison.Ordinal)
            ? AgentProtocol.FolderDriver
            : driver;
    }
}
