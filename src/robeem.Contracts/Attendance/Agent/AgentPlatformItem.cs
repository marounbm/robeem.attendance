namespace robeem.Contracts.Attendance.Agent;

/// <summary>A platform an agent can be downloaded for, and whether this server has its installer.</summary>
public sealed class AgentPlatformItem
{
    public string Key { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Gets the kind of installer: <c>Msi</c> or <c>TarGz</c>.</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether this server has the published installer for the platform.</summary>
    public bool Available { get; init; }
}
