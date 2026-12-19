namespace robeem.Application.Attendance;

/// <summary>What a downloaded package is preconfigured with.</summary>
public sealed record AgentCredentials(int AgentId, string Name, string AgentKey, string Token);
