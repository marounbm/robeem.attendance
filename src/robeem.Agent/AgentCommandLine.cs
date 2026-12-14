using robeem.Agent.Instances;

namespace robeem.Agent;

/// <summary>
/// Reads the command line. The agent has no other arguments of its own, so anything that looks like one of its verbs but is not exactly
/// one is refused: a mistyped verb must never start a second copy of the service.
/// </summary>
public static class AgentCommandLine
{
    public const string InstanceOption = "--instance";
    public const string AddInstanceVerb = "--add-instance";
    public const string RemoveInstanceVerb = "--remove-instance";
    public const string ListInstancesVerb = "--list-instances";
    public const string StopInstancesVerb = "--stop-instances";
    public const string StartInstancesVerb = "--start-instances";
    public const string RemoveInstancesVerb = "--remove-instances";

    public static AgentCommand Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return new AgentCommand(AgentCommandKind.Run);
        }

        return args[0] switch
        {
            ConfigImport.Verb => WithArgument(args, AgentCommandKind.ImportConfigBeside, "a path to the installer"),
            AddInstanceVerb => WithArgument(args, AgentCommandKind.AddInstance, "the package folder or its agent.bin"),
            RemoveInstanceVerb => RemoveOf(args),
            ListInstancesVerb => WithoutArgument(args, AgentCommandKind.ListInstances),
            StopInstancesVerb => WithoutArgument(args, AgentCommandKind.StopInstances),
            StartInstancesVerb => WithoutArgument(args, AgentCommandKind.StartInstances),
            RemoveInstancesVerb => WithoutArgument(args, AgentCommandKind.RemoveInstances),
            InstanceOption => RunOf(args),
            var other when LooksLikeOurVerb(other) => Invalid($"{other} is not a command of the agent. {AgentCommand.Usage}"),
            _ => new AgentCommand(AgentCommandKind.Run),
        };
    }

    // A mistyped verb (--stop-instance) must not fall through to running the service.
    private static bool LooksLikeOurVerb(string arg) =>
        arg.StartsWith("--", StringComparison.Ordinal) && (arg.Contains("instance", StringComparison.OrdinalIgnoreCase) || arg.Contains("config", StringComparison.OrdinalIgnoreCase));

    private static AgentCommand RunOf(string[] args)
    {
        if (args.Length != 2)
        {
            return Invalid($"{InstanceOption} takes the agent's key and nothing else.");
        }

        return AgentInstances.IsValidKey(args[1])
            ? new AgentCommand(AgentCommandKind.Run, Instance: args[1])
            : Invalid("The agent key after --instance is not 1 to 32 lower-case letters and digits.");
    }

    private static AgentCommand RemoveOf(string[] args)
    {
        var command = WithArgument(args, AgentCommandKind.RemoveInstance, "the agent's key");
        return command.Kind == AgentCommandKind.RemoveInstance && !AgentInstances.IsValidKey(command.Argument)
            ? Invalid("The agent key is not 1 to 32 lower-case letters and digits.")
            : command;
    }

    private static AgentCommand WithArgument(string[] args, AgentCommandKind kind, string what) =>
        args.Length == 2 && args[1].Length > 0 ? new AgentCommand(kind, args[1]) : Invalid($"{args[0]} needs {what}.");

    private static AgentCommand WithoutArgument(string[] args, AgentCommandKind kind) =>
        args.Length == 1 ? new AgentCommand(kind) : Invalid($"{args[0]} takes no argument.");

    private static AgentCommand Invalid(string problem) => new(AgentCommandKind.Invalid, Problem: problem);
}
