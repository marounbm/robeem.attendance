namespace robeem.Contracts.Attendance.Agent;

/// <summary>The platforms an agent is published for. The key is the .NET runtime identifier and is part of the installer's file name.</summary>
public static class AgentPlatforms
{
    public const string Default = "win-x64";

    public static readonly IReadOnlyList<AgentPlatform> All =
    [
        new("win-x64", "Windows 64-bit", "robeem-agent-win-x64.msi", AgentInstallerKind.Msi),
        new("win-x86", "Windows 32-bit", "robeem-agent-win-x86.msi", AgentInstallerKind.Msi),
        new("linux-x64", "Linux 64-bit (x64)", "robeem-agent-linux-x64.tar.gz", AgentInstallerKind.TarGz),
        new("linux-arm64", "Linux ARM 64-bit", "robeem-agent-linux-arm64.tar.gz", AgentInstallerKind.TarGz),
        new("osx-arm64", "macOS Apple silicon", "robeem-agent-osx-arm64.tar.gz", AgentInstallerKind.TarGz),
        new("osx-x64", "macOS Intel", "robeem-agent-osx-x64.tar.gz", AgentInstallerKind.TarGz),
    ];

    /// <summary>The platform with this key (ignoring case), or null.</summary>
    public static AgentPlatform? Find(string? key) =>
        string.IsNullOrWhiteSpace(key) ? null : All.FirstOrDefault(p => string.Equals(p.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
}
