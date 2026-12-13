namespace robeem.Application.Attendance;

/// <summary>The answer to deleting an agent: what happened and, when it was refused, why.</summary>
public sealed record AgentDeleteResult(AgentDeleteOutcome Outcome, string Message = "");
