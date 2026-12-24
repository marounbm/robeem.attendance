using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace robeem.Agent.Storage;

/// <summary>
/// The punches taken from one machine, remembered by identity (the punch's transaction id: user, second, type) so that a punch is taken once
/// whatever its date, even after the agent restarts. It is a file of its own per machine, <c>punches-{deviceId}.bin</c>: a short header, then
/// 12 bytes a punch (8 of the id's hash, 4 for the day of the punch), appended as punches are taken. The machine's log is never used as the
/// memory (its position or count change when it is cleared), and a punch older than the retention is forgotten, so the file stays bounded.
/// </summary>
public sealed class PunchMemory
{
    private const int RecordSize = 12;
    private static readonly byte[] Header = [(byte)'R', (byte)'B', (byte)'P', (byte)'M', 1];

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<ulong, int> _taken = [];
    private DateTime _lastPrune = DateTime.MinValue;

    internal PunchMemory(string path)
    {
        _path = path;
        Exists = Load();
    }

    /// <summary>Gets a value indicating whether the memory has been started for this machine (its file is there). False until the first read has been taken.</summary>
    public bool Exists { get; private set; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _taken.Count;
            }
        }
    }

    public bool Contains(string transactionId)
    {
        lock (_gate)
        {
            return _taken.ContainsKey(Hash(transactionId));
        }
    }

    /// <summary>Remembers punches as taken, saving them before it returns. Starts the file when it is not there yet, even with nothing to add.</summary>
    public void Add(IEnumerable<(string TransactionId, DateTime Time)> punches)
    {
        lock (_gate)
        {
            var added = new List<byte>();
            foreach (var (id, time) in punches)
            {
                var hash = Hash(id);
                if (_taken.TryAdd(hash, DayOf(time)))
                {
                    var record = new byte[RecordSize];
                    BinaryPrimitives.WriteUInt64LittleEndian(record, hash);
                    BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), _taken[hash]);
                    added.AddRange(record);
                }
            }

            if (added.Count == 0 && Exists)
            {
                return;
            }

            using var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            if (file.Length == 0)
            {
                file.Write(Header);
            }

            file.Seek(0, SeekOrigin.End);
            file.Write(added.ToArray());
            file.Flush(flushToDisk: true);
            Exists = true;
        }
    }

    /// <summary>
    /// Forgets the punches older than <paramref name="floor"/>, which a read no longer takes anyway; at most once an hour, since it rewrites the
    /// file. Returns how many were forgotten.
    /// </summary>
    public int PruneIfDue(DateTime now, DateTime floor)
    {
        lock (_gate)
        {
            if (!Exists || now - _lastPrune < TimeSpan.FromHours(1))
            {
                return 0;
            }

            _lastPrune = now;
            var oldest = DayOf(floor);
            var forgotten = _taken.Where(t => t.Value < oldest).Select(t => t.Key).ToList();
            if (forgotten.Count == 0)
            {
                return 0;
            }

            forgotten.ForEach(h => _taken.Remove(h));
            var temporary = _path + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(Header);
                foreach (var (hash, day) in _taken)
                {
                    var record = new byte[RecordSize];
                    BinaryPrimitives.WriteUInt64LittleEndian(record, hash);
                    BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), day);
                    file.Write(record);
                }

                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
            return forgotten.Count;
        }
    }

    // The first 8 bytes of SHA-256: the same on every run and computer (string.GetHashCode is not), and 100,000 punches collide with a chance of about 1 in 3 billion.
    private static ulong Hash(string transactionId) =>
        BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(transactionId)));

    private static int DayOf(DateTime time) => DateOnly.FromDateTime(time).DayNumber;

    // A power cut can leave half a record at the end: it is cut off. A file that is not ours is set aside and the memory starts again.
    private bool Load()
    {
        if (!File.Exists(_path))
        {
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(_path);
            if (bytes.Length < Header.Length || !bytes.AsSpan(0, Header.Length).SequenceEqual(Header))
            {
                File.Move(_path, _path + ".unreadable", overwrite: true);
                return false;
            }

            var count = (bytes.Length - Header.Length) / RecordSize;
            for (var i = 0; i < count; i++)
            {
                var record = bytes.AsSpan(Header.Length + (i * RecordSize), RecordSize);
                _taken[BinaryPrimitives.ReadUInt64LittleEndian(record)] = BinaryPrimitives.ReadInt32LittleEndian(record[8..]);
            }

            if ((bytes.Length - Header.Length) % RecordSize != 0)
            {
                using var file = new FileStream(_path, FileMode.Open, FileAccess.Write, FileShare.Read);
                file.SetLength(Header.Length + ((long)count * RecordSize));
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
