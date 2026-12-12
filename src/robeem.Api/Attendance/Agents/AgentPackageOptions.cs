namespace robeem.Api.Attendance.Agents;

/// <summary>Where the agent's binaries are, and the address the downloaded agent is told to call.</summary>
public sealed class AgentPackageOptions
{
    public const string SectionName = "Agent";

    /// <summary>The name of the published agent installer (an MSI) inside <see cref="PackagesFolder"/>.</summary>
    public const string InstallerName = "robeem-agent-win-x64.msi";

    /// <summary>Gets or sets the folder <c>scripts/publish-agent.ps1</c> publishes the agent installer to. Relative paths start at the Api's content root.</summary>
    public string PackagesFolder { get; set; } = "agent-packages";

    /// <summary>
    /// Gets or sets the address of this Api as the office reaches it, e.g. <c>https://attendance.example.com</c>. Empty: the address the
    /// download request came in on, which is right for a server that is not behind a proxy.
    /// </summary>
    public string PublicApiBaseUrl { get; set; } = string.Empty;
}
