using robeem.Contracts.Attendance;

namespace robeem.Application.Attendance;

/// <summary>What the server did with a file an agent found in a watched folder.</summary>
/// <param name="Outcome">Accepted, a folder that is not the agent's (<see cref="AgentPunchOutcome.UnknownDevice"/>), or refused.</param>
/// <param name="Result">The batch the file was stored in, when it was.</param>
/// <param name="Message">Why a file was refused, in words fit to show on the agent's computer.</param>
public sealed record AgentFileReceipt(AgentPunchOutcome Outcome, AttendanceIngestionResult? Result = null, string? Message = null);
