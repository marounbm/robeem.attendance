namespace robeem.Application.Attendance;

/// <summary>The answer to a <i>Sync now</i>: what happened and, when it was refused, why.</summary>
public sealed record AgentSyncRequestResult(AgentSyncOutcome Outcome, string Message = "");
