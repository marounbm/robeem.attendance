namespace robeem.Contracts.Attendance.Agent;

/// <summary>How an agent for a platform is installed.</summary>
public enum AgentInstallerKind
{
    /// <summary>A Windows installer (<c>.msi</c>) that installs the agent as a service; the package is a zip of it and <c>agent.bin</c>.</summary>
    Msi,

    /// <summary>A <c>.tar.gz</c> with the agent and an <c>install.sh</c> (systemd on Linux, launchd on macOS); <c>agent.bin</c> is put inside it.</summary>
    TarGz,
}
