namespace robeem.Contracts.Attendance.Agent;

/// <summary>A kind of computer an agent can be made for.</summary>
public sealed record AgentPlatform(string Key, string DisplayName, string InstallerFile, AgentInstallerKind Kind);
