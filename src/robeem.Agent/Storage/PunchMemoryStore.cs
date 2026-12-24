namespace robeem.Agent.Storage;

/// <summary>The <see cref="PunchMemory"/> of every machine, opened from the agent's data folder the first time it is asked for.</summary>
public sealed class PunchMemoryStore
{
    private readonly object _gate = new();
    private readonly string _folder;
    private readonly Dictionary<int, PunchMemory> _memories = [];

    public PunchMemoryStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _folder = folder;
    }

    public PunchMemory Get(int deviceId)
    {
        lock (_gate)
        {
            if (!_memories.TryGetValue(deviceId, out var memory))
            {
                memory = new PunchMemory(Path.Combine(_folder, $"punches-{deviceId}.bin"));
                _memories[deviceId] = memory;
            }

            return memory;
        }
    }
}
