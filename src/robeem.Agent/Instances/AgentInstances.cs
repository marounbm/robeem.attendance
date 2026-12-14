using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace robeem.Agent.Instances;

/// <summary>
/// Names, folders and ports of the agents that share one computer. The agent installed by the MSI is the <i>default</i> instance; every other
/// agent is an <i>additional instance</i>: the same program started with <c>--instance {key}</c> as its own service, with its own sealed
/// configuration, queue, logs and status page port.
/// </summary>
public static partial class AgentInstances
{
    public const string DefaultServiceName = "RobeemAgent";

    /// <summary>The port of the default agent's status page; an instance takes the next free one from <see cref="FirstInstancePort"/>.</summary>
    public const int DefaultPort = 5199;

    public const int FirstInstancePort = 5200;

    public const int MaxKeyLength = 32;

    private const string InstancesFolderName = "instances";

    /// <summary>Whether <paramref name="key"/> can be a service name and a folder name: lower-case letters and digits only (the server's keys are 12 hex characters).</summary>
    public static bool IsValidKey([NotNullWhen(true)] string? key) => key is { Length: > 0 and <= MaxKeyLength } && KeyPattern().IsMatch(key);

    /// <summary>The Windows service of the instance <paramref name="key"/>.</summary>
    public static string ServiceName(string key) => $"{DefaultServiceName}-{Checked(key)}";

    /// <summary>The folder that holds every additional instance, inside <paramref name="dataRoot"/> (the default agent's data folder).</summary>
    public static string InstancesFolder(string dataRoot) => Path.Combine(dataRoot, InstancesFolderName);

    /// <summary>The folder of the instance <paramref name="key"/>: its sealed configuration, queue, state and logs.</summary>
    public static string Folder(string dataRoot, string key) => Path.Combine(InstancesFolder(dataRoot), Checked(key));

    public static string ConfigPath(string dataRoot, string key) => Path.Combine(Folder(dataRoot, key), ConfigImport.FileName);

    /// <summary>
    /// The first port from <paramref name="first"/> that is not in <paramref name="taken"/> and that <paramref name="isFree"/> says nobody listens on.
    /// </summary>
    public static int NextFreePort(IEnumerable<int> taken, Func<int, bool> isFree, int first = FirstInstancePort)
    {
        var used = taken.ToHashSet();
        for (var port = first; port <= 65535; port++)
        {
            if (!used.Contains(port) && isFree(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException("No free port is left for another agent's status page.");
    }

    /// <summary>Whether the loopback port can be listened on now (the status page is served on the loopback address only).</summary>
    public static bool IsPortFree(int port)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>The <c>Agent:AgentKey</c> of a configuration; null when it has none or the JSON cannot be read.</summary>
    public static string? KeyOf(byte[] json) => ReadString(json, "AgentKey");

    /// <summary>The <c>Agent:Name</c> of a configuration; empty when it has none.</summary>
    public static string NameOf(byte[] json) => ReadString(json, "Name") ?? string.Empty;

    /// <summary>The <c>Agent:StatusPort</c> of a configuration; null when it has none.</summary>
    public static int? PortOf(byte[] json) => int.TryParse(ReadString(json, "StatusPort"), out var port) ? port : null;

    /// <summary>The configuration with the instance's status page port and data folder written into its <c>Agent</c> section.</summary>
    public static byte[] WithInstanceSettings(byte[] json, int port, string dataFolder)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("The configuration is not a JSON object.");
        var agent = root[AgentOptions.SectionName] as JsonObject ?? throw new InvalidDataException("The configuration has no Agent section.");
        agent["StatusPort"] = port;
        agent["DataFolder"] = dataFolder;
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private static string? ReadString(byte[] json, string name)
    {
        try
        {
            return (JsonNode.Parse(json) as JsonObject)?[AgentOptions.SectionName] is JsonObject agent ? agent[name]?.ToString() : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            // The message of a JSON error may quote the file, which holds a token: nothing of it is kept.
            return null;
        }
    }

    private static string Checked(string key) =>
        IsValidKey(key) ? key : throw new ArgumentException("An agent key is 1 to 32 lower-case letters and digits.", nameof(key));

    [GeneratedRegex("^[a-z0-9]+$")]
    private static partial Regex KeyPattern();
}
