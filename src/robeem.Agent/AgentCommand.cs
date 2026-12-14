namespace robeem.Agent;

/// <summary>A parsed command line.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Argument">The path (import, add) or key (remove) the verb takes.</param>
/// <param name="Instance">For <see cref="AgentCommandKind.Run"/>: the instance to run; null for the default agent.</param>
/// <param name="Problem">For <see cref="AgentCommandKind.Invalid"/>: what is wrong.</param>
public sealed record AgentCommand(AgentCommandKind Kind, string? Argument = null, string? Instance = null, string? Problem = null)
{
    public static readonly string Usage =
        "Usage: robeem.Agent.exe [--instance <key>]\n" +
        "       robeem.Agent.exe --add-instance <package folder or agent.bin>\n" +
        "       robeem.Agent.exe --remove-instance <key>\n" +
        "       robeem.Agent.exe --list-instances";
}
