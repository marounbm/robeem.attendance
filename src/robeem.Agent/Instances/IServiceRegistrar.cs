namespace robeem.Agent.Instances;

/// <summary>What the instance installer needs of the operating system's service manager, so that a test can use a fake and never start a real service.</summary>
public interface IServiceRegistrar
{
    bool Exists(string serviceName);

    /// <summary>Registers an automatic service that runs <c>"{exePath}" --instance {key}</c>, restarts after a failure and carries <paramref name="description"/>.</summary>
    void Create(string serviceName, string displayName, string description, string exePath, string key);

    /// <summary>Starts the service; one that already runs is left running.</summary>
    void Start(string serviceName);

    /// <summary>Stops the service; one that is not running, or not there, is not an error.</summary>
    void Stop(string serviceName);

    /// <summary>Removes the service (stopped first); one that is not there is not an error.</summary>
    void Delete(string serviceName);
}
