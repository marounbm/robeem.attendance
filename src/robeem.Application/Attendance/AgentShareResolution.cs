namespace robeem.Application.Attendance;

/// <summary>The share sign-ins an agent's configuration carries, or why they cannot be made. The problem never holds a secret.</summary>
public sealed record AgentShareResolution(IReadOnlyList<AgentShareSecret> Shares, string? Problem = null)
{
    public bool Succeeded => Problem is null;
}
