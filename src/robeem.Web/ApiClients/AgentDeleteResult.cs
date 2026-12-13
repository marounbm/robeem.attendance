namespace robeem.Web.ApiClients;

/// <summary>The answer to deleting an agent: deleted, no such agent, or refused with the server's reason.</summary>
public sealed record AgentDeleteResult(bool Found, string? Problem)
{
    public bool Succeeded => Found && Problem is null;
}
