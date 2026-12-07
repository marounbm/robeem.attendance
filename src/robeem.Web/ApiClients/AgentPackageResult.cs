namespace robeem.Web.ApiClients;

/// <summary>What asking for an agent's package came to: the zip, or the reason the server would not make it.</summary>
public sealed record AgentPackageResult(byte[]? Content, string FileName, string? Problem)
{
    public bool Succeeded => Content is not null;
}
