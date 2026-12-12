namespace robeem.Web.ApiClients;

/// <summary>The answer to a <i>Sync now</i>: asked, no such agent, or refused with the server's reason.</summary>
public sealed record AgentSyncNowResult(bool Found, string? Problem)
{
    public bool Succeeded => Found && Problem is null;
}
