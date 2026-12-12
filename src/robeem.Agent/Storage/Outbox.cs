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

    /// <summary>
    /// One page of the punches waiting to be sent, in the order they will go (oldest batch first), for one device or all. The queue is only
    /// read: nothing is sent, moved or deleted. A page past the end answers the last page.
    /// </summary>
    public WaitingPage Waiting(int? deviceId, int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize, 1, WaitingPage.MaxPageSize);

        // First the size of each batch, then only the files the page lies in: a long outage can leave many batches.
        var batches = new List<(string File, int Count)>();
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json").Order(StringComparer.Ordinal))
        {
            if (Read(file) is { } batch && (deviceId is null || batch.DeviceId == deviceId))
            {
                batches.Add((file, batch.Punches.Count));
            }
        }

        var total = batches.Sum(b => b.Count);
        page = Math.Clamp(page, 1, Math.Max(1, (total + pageSize - 1) / pageSize));

        var items = new List<WaitingPunch>();
        var skip = (page - 1) * pageSize;
        foreach (var (file, count) in batches)
        {
            if (items.Count >= pageSize)
            {
                break;
            }

            if (skip >= count)
            {
                skip -= count;
                continue;
            }

            // A batch the sender has confirmed since the first look is gone: the page just has fewer rows.
            if (Read(file) is { } batch)
            {
                items.AddRange(batch.Punches.Skip(skip).Take(pageSize - items.Count).Select(p => new WaitingPunch(batch.DeviceId, batch.ExtractedAt, p)));
            }

            skip = 0;
        }

        return new WaitingPage(items, total, page, pageSize);
    }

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
            // Opened so that the sender can delete the file while this reads it (the status page and a Sync now read the queue too):
            // a reader that blocks the delete makes the sender's confirmed batch fail to leave the queue.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return JsonSerializer.Deserialize<AgentPunchBatch>(reader.ReadToEnd(), Json);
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

    /// <summary>A punch that has been read from a machine and is waiting to go to the server.</summary>
    public sealed record WaitingPunch(int DeviceId, DateTimeOffset ExtractedAt, AgentPunch Punch);

    /// <summary>One page of the waiting punches, with how many there are in all.</summary>
    public sealed record WaitingPage(IReadOnlyList<WaitingPunch> Items, int Total, int Page, int PageSize)
    {
        public const int MaxPageSize = 200;

        public int PageCount => Math.Max(1, (Total + PageSize - 1) / PageSize);
    }
}
