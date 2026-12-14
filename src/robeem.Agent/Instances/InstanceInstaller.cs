namespace robeem.Agent.Instances;

/// <summary>
/// Adds, replaces, removes and lists the additional agents of this computer. An instance is a sealed <c>agent.bin</c> in its own folder and a
/// service of its own that runs the same program with <c>--instance {key}</c>. The default agent (the MSI's) is not managed here.
/// </summary>
public sealed class InstanceInstaller
{
    private readonly IServiceRegistrar _services;
    private readonly string _dataRoot;
    private readonly string _exePath;
    private readonly Func<int, bool> _isPortFree;
    private readonly bool _restrictAccess;

    /// <param name="services">The service manager.</param>
    /// <param name="dataRoot">The default agent's data folder, which holds the <c>instances</c> folder.</param>
    /// <param name="exePath">The program every instance's service runs.</param>
    /// <param name="isPortFree">Whether nothing listens on a loopback port now.</param>
    /// <param name="restrictAccess">False only in tests: a configuration closed to everyone but the system cannot be read back by them.</param>
    public InstanceInstaller(IServiceRegistrar services, string dataRoot, string exePath, Func<int, bool> isPortFree, bool restrictAccess = true)
    {
        _services = services;
        _dataRoot = dataRoot;
        _exePath = exePath;
        _isPortFree = isPortFree;
        _restrictAccess = restrictAccess;
    }

    /// <summary>The installer for this computer: the Windows service manager, the machine's data folder, and the program that is running.</summary>
    public static InstanceInstaller ForThisComputer(string installFolder) =>
        new(new ScServiceRegistrar(), AgentOptions.DefaultDataFolder(), Path.Combine(installFolder, "robeem.Agent.exe"), AgentInstances.IsPortFree);

    /// <summary>
    /// Makes the instance of the agent whose configuration is <paramref name="json"/>, or replaces its configuration. A new instance takes the
    /// next free status page port; a replaced one keeps its own, so a restart does not move the page.
    /// </summary>
    /// <param name="json">The package's configuration, validated by the caller.</param>
    /// <param name="start">Whether to start the service (a replaced one is restarted). False while the installer runs: it starts them all at its end.</param>
    public InstanceChange AddOrReplace(byte[] json, bool start)
    {
        var key = AgentInstances.KeyOf(json);
        if (!AgentInstances.IsValidKey(key))
        {
            throw new InvalidDataException("The configuration has no usable agent key.");
        }

        var serviceName = AgentInstances.ServiceName(key);
        var configPath = AgentInstances.ConfigPath(_dataRoot, key);
        var existing = ReadExisting(configPath);
        var change = File.Exists(configPath) ? InstanceChange.Replaced : InstanceChange.Added;

        var folder = AgentInstances.Folder(_dataRoot, key);
        var port = existing?.Port is { } kept && kept > 0
            ? kept
            : AgentInstances.NextFreePort(TakenPorts(except: key), _isPortFree);
        var sealedJson = AgentInstances.WithInstanceSettings(json, port, folder);

        if (change == InstanceChange.Replaced && start)
        {
            _services.Stop(serviceName);
        }

        Directory.CreateDirectory(folder);
        ConfigImport.Write(configPath, AgentConfigFile.Seal(sealedJson, toThisComputer: _restrictAccess), _restrictAccess);

        if (!_services.Exists(serviceName))
        {
            var name = AgentInstances.NameOf(json);
            var label = name.Length > 0 ? name : key;
            _services.Create(serviceName, $"robeem Attendance Agent ({label})", $"robeem attendance agent {label} ({key}): reads attendance machines and folders and sends their punches to robeem.", _exePath, key);
        }

        if (start)
        {
            _services.Start(serviceName);
        }

        return change;
    }

    /// <summary>
    /// Removes the instance: its service and its configuration (the token). Its queue and logs stay, as the default agent's do when it is uninstalled.
    /// </summary>
    /// <returns>False when there was no such instance.</returns>
    public bool Remove(string key)
    {
        var serviceName = AgentInstances.ServiceName(key);
        var configPath = AgentInstances.ConfigPath(_dataRoot, key);
        var found = File.Exists(configPath) || _services.Exists(serviceName);

        _services.Delete(serviceName);
        if (File.Exists(configPath))
        {
            File.Delete(configPath);
        }

        return found;
    }

    /// <summary>Every additional instance with a configuration in this computer's instances folder, by key.</summary>
    public IReadOnlyList<InstanceInfo> List()
    {
        var root = AgentInstances.InstancesFolder(_dataRoot);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateDirectories(root)
            .Select(Path.GetFileName)
            .Where(key => AgentInstances.IsValidKey(key) && File.Exists(AgentInstances.ConfigPath(_dataRoot, key!)))
            .Order(StringComparer.Ordinal)
            .Select(key => Describe(key!))
            .ToList();
    }

    /// <summary>Stops every instance's service. One that cannot be stopped does not keep the others running.</summary>
    /// <returns>The keys of the instances that could not be stopped.</returns>
    public IReadOnlyList<string> StopAll() => ForEach(key => _services.Stop(AgentInstances.ServiceName(key)));

    /// <summary>Starts every instance's service. One that cannot be started does not keep the others from starting.</summary>
    /// <returns>The keys of the instances that could not be started.</returns>
    public IReadOnlyList<string> StartAll() => ForEach(key => _services.Start(AgentInstances.ServiceName(key)));

    /// <summary>Removes every instance (see <see cref="Remove"/>); the uninstall of the program does this.</summary>
    /// <returns>The keys of the instances that could not be removed.</returns>
    public IReadOnlyList<string> RemoveAll() => ForEach(key => Remove(key));

    private static (string Name, int? Port)? ReadExisting(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return null;
        }

        try
        {
            var json = AgentConfigFile.ReadJson(configPath);
            return (AgentInstances.NameOf(json), AgentInstances.PortOf(json));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private List<string> ForEach(Action<string> action)
    {
        var failed = new List<string>();
        foreach (var instance in List())
        {
            try
            {
                action(instance.Key);
            }
            catch (ServiceRegistrarException)
            {
                failed.Add(instance.Key);
            }
        }

        return failed;
    }

    private InstanceInfo Describe(string key)
    {
        var configured = ReadExisting(AgentInstances.ConfigPath(_dataRoot, key));
        return new InstanceInfo(
            key,
            configured?.Name ?? string.Empty,
            configured?.Port ?? 0,
            AgentInstances.Folder(_dataRoot, key),
            _services.Exists(AgentInstances.ServiceName(key)));
    }

    // Every port an instance or the default agent holds, apart from the one being replaced.
    private List<int> TakenPorts(string except)
    {
        var taken = new List<int> { AgentInstances.DefaultPort };
        taken.AddRange(List().Where(i => i.Key != except && i.StatusPort > 0).Select(i => i.StatusPort));
        return taken;
    }
}
