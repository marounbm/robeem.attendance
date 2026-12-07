using System.Text.Json;

namespace robeem.Agent.Storage;

/// <summary>
/// The agent's memory of its machines, written to <c>state.json</c> after every change by writing a new file and swapping it in, so a
/// power cut leaves the old state or the new one and never half of either.
/// </summary>
public sealed class AgentStateStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<int, DeviceState> _devices;

    public AgentStateStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "state.json");
        _devices = Load(_path);
    }

    public IReadOnlyList<DeviceState> Snapshot()
    {
        lock (_gate)
        {
            return _devices.Values.Select(Copy).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public DeviceState Get(int deviceId)
    {
        lock (_gate)
        {
            return _devices.TryGetValue(deviceId, out var state) ? Copy(state) : new DeviceState { DeviceId = deviceId };
        }
    }

    /// <summary>Changes one machine's state and saves. The machine's row is made when it is first named.</summary>
    public void Update(int deviceId, Action<DeviceState> change)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceId, out var state))
            {
                state = new DeviceState { DeviceId = deviceId };
                _devices[deviceId] = state;
            }

            change(state);
            Save();
        }
    }

    /// <summary>Forgets the machines the server no longer assigns to this agent.</summary>
    public void Keep(IReadOnlyCollection<int> deviceIds)
    {
        lock (_gate)
        {
            if (_devices.Keys.Where(id => !deviceIds.Contains(id)).ToList() is { Count: > 0 } gone)
            {
                gone.ForEach(id => _devices.Remove(id));
                Save();
            }
        }
    }

    private static DeviceState Copy(DeviceState s)
    {
        var copy = JsonSerializer.Deserialize<DeviceState>(JsonSerializer.Serialize(s))!;
        return copy;
    }

    private static Dictionary<int, DeviceState> Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? (JsonSerializer.Deserialize<List<DeviceState>>(File.ReadAllText(path)) ?? []).ToDictionary(d => d.DeviceId)
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // An unreadable state is started again: the worst that costs is sending the punches inside the look-back once more, which the
            // server absorbs (raw storage keeps every copy, and normalization recognises a punch it already has).
            return [];
        }
    }

    private void Save()
    {
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_devices.Values.ToList(), Json));
        File.Move(temporary, _path, overwrite: true);
    }
}
