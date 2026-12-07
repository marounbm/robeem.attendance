using System.Text.Json;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Storage;

/// <summary>
/// The durable queue between reading a machine and the server: one file per batch of punches, written whole before the agent counts the
/// punches as taken, and deleted only when the server has confirmed them. While the server cannot be reached, the files wait.
/// </summary>
public sealed class Outbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _folder;
    private readonly string _rejected;
    private long _counter;

    public Outbox(string dataFolder)
    {
        _folder = Path.Combine(dataFolder, "outbox");
        _rejected = Path.Combine(dataFolder, "rejected");
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(_rejected);
    }

    public int Count => Directory.EnumerateFiles(_folder, "*.json").Count();

    /// <summary>The number of punches waiting for one device.</summary>
    public int PunchesWaiting(int deviceId) =>
        Directory.EnumerateFiles(_folder, "*.json").Sum(file => Read(file) is { } batch && batch.DeviceId == deviceId ? batch.Punches.Count : 0);

    public void Enqueue(AgentPunchBatch batch)
    {
        var name = $"{DateTime.UtcNow.Ticks:D19}-{Interlocked.Increment(ref _counter):D6}.json";
        var temporary = Path.Combine(_folder, name + ".tmp");
        File.WriteAllText(temporary, JsonSerializer.Serialize(batch, Json));
        File.Move(temporary, Path.Combine(_folder, name));
    }

    /// <summary>The oldest queued batch, or null when none waits. A file that cannot be read is set aside so it cannot block the rest.</summary>
    public Entry? Peek()
    {
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json").Order(StringComparer.Ordinal))
        {
            if (Read(file) is { } batch)
            {
                return new Entry(file, batch);
            }

            Reject(file);
        }

        return null;
    }

    public void Complete(Entry entry) => File.Delete(entry.Path);

    /// <summary>Sets a batch the server will never take aside, where it can be looked at, instead of sending it again for ever.</summary>
    public void Reject(Entry entry) => Reject(entry.Path);

    private static AgentPunchBatch? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<AgentPunchBatch>(File.ReadAllText(file), Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private void Reject(string file) =>
        File.Move(file, Path.Combine(_rejected, Path.GetFileName(file)), overwrite: true);

    /// <summary>One queued batch: where it is kept, and what it holds.</summary>
    public sealed record Entry(string Path, AgentPunchBatch Batch);
}
