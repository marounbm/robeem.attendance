namespace robeem.Agent;

/// <summary>What the agent's program was asked to do.</summary>
public enum AgentCommandKind
{
    /// <summary>Run as the agent (a service, or in a console): the default agent, or the instance named by <see cref="AgentCommand.Instance"/>.</summary>
    Run,

    /// <summary>Put the package's <c>agent.bin</c> beside an installer where the agent reads it (the installer runs this).</summary>
    ImportConfigBeside,

    AddInstance,

    RemoveInstance,

    ListInstances,

    /// <summary>Stop every additional instance's service (the installer, before it replaces the program).</summary>
    StopInstances,

    /// <summary>Start every additional instance's service (the installer, once the program is in place).</summary>
    StartInstances,

    /// <summary>Remove every additional instance (the installer, on uninstall).</summary>
    RemoveInstances,

    /// <summary>The arguments mean nothing; <see cref="AgentCommand.Problem"/> says why.</summary>
    Invalid,
}
