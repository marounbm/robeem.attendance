namespace robeem.Api.Attendance.Agents;

/// <summary>A package ready to download.</summary>
public sealed record AgentPackage(byte[] Bytes, string ContentType, string FileName);
