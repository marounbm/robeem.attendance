using robeem.Contracts.Attendance;

namespace robeem.Application.Attendance;

public sealed record AgentPunchReceipt(AgentPunchOutcome Outcome, AttendanceIngestionResult? Result = null, string? Message = null);
