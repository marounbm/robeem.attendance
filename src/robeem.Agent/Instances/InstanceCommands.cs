using System.Globalization;

namespace robeem.Agent.Instances;

/// <summary>
/// The command-line verbs that manage the additional agents (<c>--add-instance</c>, <c>--remove-instance</c>, <c>--list-instances</c> and the three
/// the installer runs). They print what was done and never a configuration or a token.
/// </summary>
public static class InstanceCommands
{
    /// <summary>Runs <paramref name="command"/>; the exit code (0 done, 1 not).</summary>
    /// <param name="command">One of the instance verbs.</param>
    /// <param name="installFolder">The folder of the program and of the default agent's configuration.</param>
    /// <param name="instances">The installer of additional instances.</param>
    /// <param name="output">Where what was done is said.</param>
    /// <param name="error">Where a failure is said.</param>
    /// <param name="restrictAccess">False only in tests.</param>
    public static int Run(AgentCommand command, string installFolder, InstanceInstaller instances, TextWriter output, TextWriter error, bool restrictAccess = true)
    {
        try
        {
            return command.Kind switch
            {
                AgentCommandKind.AddInstance => Add(command.Argument!, installFolder, instances, output, error),
                AgentCommandKind.RemoveInstance => Remove(command.Argument!, instances, output, error),
                AgentCommandKind.ListInstances => List(instances, output),
                AgentCommandKind.StopInstances => Bulk(instances.StopAll(), "stop", error),
                AgentCommandKind.StartInstances => Bulk(instances.StartAll(), "start", error),
                AgentCommandKind.RemoveInstances => Bulk(instances.RemoveAll(), "remove", error),
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Not an instance command."),
            };
        }
        catch (Exception ex) when (ex is ServiceRegistrarException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Add(string path, string installFolder, InstanceInstaller instances, TextWriter output, TextWriter error)
    {
        // A folder is the unzipped package; a file is the agent.bin, or the installer lying beside it.
        var source = Directory.Exists(path)
            ? Path.Combine(path, ConfigImport.FileName)
            : string.Equals(Path.GetFileName(path), ConfigImport.FileName, StringComparison.OrdinalIgnoreCase)
                ? path
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty, ConfigImport.FileName);
        if (!File.Exists(source))
        {
            error.WriteLine($"{ConfigImport.FileName} was not found ({source}). Give the folder of the unzipped package.");
            return 1;
        }

        byte[] json;
        try
        {
            json = AgentConfigFile.ReadJson(source);
        }
        catch (InvalidDataException)
        {
            error.WriteLine($"{source} cannot be used: it is not an {ConfigImport.FileName} made by robeem, or it was changed.");
            return 1;
        }

        if (ConfigImport.Problems(json) is { Count: > 0 } problems)
        {
            error.WriteLine($"{source} cannot be used: {string.Join(" ", problems)}");
            return 1;
        }

        var key = AgentInstances.KeyOf(json);
        if (!AgentInstances.IsValidKey(key))
        {
            error.WriteLine($"{source} cannot be added as another agent: its agent key is not 1 to {AgentInstances.MaxKeyLength} lower-case letters and digits.");
            return 1;
        }

        var another = ConfigImport.IsAnotherAgentThanTheInstalled(json, Path.Combine(installFolder, ConfigImport.FileName), Path.Combine(installFolder, ConfigImport.LegacyFileName));
        if (!another && DefaultAgentIsInstalled(installFolder))
        {
            error.WriteLine($"Agent {key} is the agent this computer's installer already runs. Install its package with the installer to replace it.");
            return 1;
        }

        var change = instances.AddOrReplace(json, start: true);
        var info = instances.List().First(i => i.Key == key);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{(change == InstanceChange.Added ? "Added" : "Replaced")} agent {key} as the service {AgentInstances.ServiceName(key)}; its status page is http://127.0.0.1:{info.StatusPort}/"));
        return 0;
    }

    private static bool DefaultAgentIsInstalled(string installFolder) =>
        File.Exists(Path.Combine(installFolder, ConfigImport.FileName)) || File.Exists(Path.Combine(installFolder, ConfigImport.LegacyFileName));

    private static int Remove(string key, InstanceInstaller instances, TextWriter output, TextWriter error)
    {
        if (!instances.Remove(key))
        {
            error.WriteLine($"There is no additional agent {key} on this computer. --list-instances shows them.");
            return 1;
        }

        output.WriteLine($"Removed agent {key}: its service and its configuration. Its queue and logs are kept in {AgentInstances.Folder(AgentOptions.DefaultDataFolder(), key)}.");
        return 0;
    }

    private static int List(InstanceInstaller instances, TextWriter output)
    {
        var all = instances.List();
        if (all.Count == 0)
        {
            output.WriteLine("No additional agents on this computer. The agent the installer made is the only one.");
            return 0;
        }

        foreach (var instance in all)
        {
            var name = instance.Name.Length > 0 ? instance.Name : "(configuration cannot be opened here)";
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{instance.Key}  {name}  http://127.0.0.1:{instance.StatusPort}/  service {AgentInstances.ServiceName(instance.Key)} {(instance.ServiceRegistered ? "registered" : "MISSING")}"));
        }

        return 0;
    }

    private static int Bulk(IReadOnlyList<string> failed, string verb, TextWriter error)
    {
        if (failed.Count == 0)
        {
            return 0;
        }

        error.WriteLine($"Could not {verb} the agents {string.Join(", ", failed)}.");
        return 1;
    }
}
