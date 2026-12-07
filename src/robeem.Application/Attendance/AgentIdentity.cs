namespace robeem.Application.Attendance;

/// <summary>The agent a request was proven to come from.</summary>
public sealed record AgentIdentity(int Id, string AgentKey, string Name);
