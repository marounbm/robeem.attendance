using System.Diagnostics;

namespace robeem.Agent.Instances;

/// <summary>
/// The Windows implementation: <c>sc.exe</c> with fixed arguments, started directly and never through a shell, so nothing a configuration
/// holds (a name, a key) can be read as a command. Only the service's name, key and path pass through; a token never does.
/// </summary>
public sealed class ScServiceRegistrar : IServiceRegistrar
{
    private const int ServiceDoesNotExist = 1060;
    private const int ServiceNotActive = 1062;
    private const int ServiceAlreadyRunning = 1056;
    private const int MarkedForDeletion = 1072;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    public bool Exists(string serviceName) => Run(["query", serviceName]).ExitCode != ServiceDoesNotExist;

    public void Create(string serviceName, string displayName, string description, string exePath, string key)
    {
        // sc wants "binPath=" and its value as two arguments; an argument holding quotes is escaped the way the documented form needs.
        var binPath = $"\"{exePath}\" --instance {key}";
        Succeeds(Run(["create", serviceName, "binPath=", binPath, "start=", "auto", "DisplayName=", displayName]), $"create the service {serviceName}");
        Succeeds(Run(["description", serviceName, description]), $"describe the service {serviceName}");
        Succeeds(Run(["failure", serviceName, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/5000"]), $"set the restart on failure of {serviceName}");
    }

    public void Start(string serviceName) => Succeeds(Run(["start", serviceName]), $"start the service {serviceName}", ServiceAlreadyRunning);

    public void Stop(string serviceName) => Succeeds(Run(["stop", serviceName]), $"stop the service {serviceName}", ServiceNotActive, ServiceDoesNotExist);

    public void Delete(string serviceName)
    {
        Stop(serviceName);
        Succeeds(Run(["delete", serviceName]), $"delete the service {serviceName}", ServiceDoesNotExist, MarkedForDeletion);
    }

    private static (int ExitCode, string Output) Run(string[] arguments)
    {
        var info = new ProcessStartInfo("sc.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new ServiceRegistrarException("sc.exe could not be started.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Limit))
        {
            process.Kill();
            throw new ServiceRegistrarException($"sc {arguments[0]} did not finish in {Limit.TotalSeconds:0} seconds.");
        }

        return (process.ExitCode, (output.Result + errors.Result).Trim());
    }

    private static void Succeeds((int ExitCode, string Output) result, string what, params int[] acceptable)
    {
        if (result.ExitCode == 0 || acceptable.Contains(result.ExitCode))
        {
            return;
        }

        throw new ServiceRegistrarException($"Could not {what} (sc.exe exit code {result.ExitCode}): {result.Output}");
    }
}
