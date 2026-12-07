using System.Text.Json;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// What the agent currently is told to do (the server's configuration, kept on disk so the agent keeps reading its machines when the
/// server is out of reach) and how its conversation with the server is going.
/// </summary>
public sealed class AgentRuntime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly string _cachePath;
    private AgentConfigResponse _config;

    public AgentRuntime(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        _cachePath = Path.Combine(dataFolder, "config-cache.json");
        _config = LoadCache(_cachePath);
    }

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    public DateTimeOffset? LastContactAt { get; private set; }

    public bool ServerReachable { get; private set; }

    public string Problem { get; private set; } = string.Empty;

    public AgentConfigResponse Config
    {
        get
        {
            lock (_gate)
            {
                return _config;
            }
        }
    }

    public void ConfigReceived(AgentConfigResponse config)
    {
        lock (_gate)
        {
            _config = config;
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(config, Json));
            ServerReachable = true;
            Problem = string.Empty;
            LastContactAt = DateTimeOffset.Now;
        }
    }

    public void Reached()
    {
        lock (_gate)
        {
            ServerReachable = true;
            Problem = string.Empty;
            LastContactAt = DateTimeOffset.Now;
        }
    }

    public void Unreachable(string problem)
    {
        lock (_gate)
        {
            ServerReachable = false;
            Problem = problem;
        }
    }

    private static AgentConfigResponse LoadCache(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<AgentConfigResponse>(File.ReadAllText(path), Json) ?? new AgentConfigResponse()
                : new AgentConfigResponse();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new AgentConfigResponse();
        }
    }
}
