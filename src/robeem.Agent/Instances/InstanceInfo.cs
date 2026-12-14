namespace robeem.Agent.Instances;

/// <summary>One additional agent on this computer, as <see cref="InstanceInstaller.List"/> reports it.</summary>
/// <param name="Key">The agent's key.</param>
/// <param name="Name">The agent's name; empty when its configuration cannot be opened here.</param>
/// <param name="StatusPort">The port of its status page; 0 when its configuration cannot be opened here.</param>
/// <param name="Folder">Where its configuration, queue and logs are.</param>
/// <param name="ServiceRegistered">Whether its Windows service exists.</param>
public sealed record InstanceInfo(string Key, string Name, int StatusPort, string Folder, bool ServiceRegistered);
