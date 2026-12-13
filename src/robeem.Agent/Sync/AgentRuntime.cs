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
    private readonly string _syncPath;
    private readonly Dictionary<string, DateTimeOffset> _nextRounds = [];
    private AgentConfigResponse _config;
    private SyncState _sync;
    private ConnectionAttempt? _lastConnectAttempt;

    public AgentRuntime(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        _cachePath = Path.Combine(dataFolder, "config-cache.json");
        _syncPath = Path.Combine(dataFolder, "sync-state.json");
        _config = LoadCache(_cachePath);
        _sync = LoadSync(_syncPath);
    }

    /// <summary>Gets the number of the last <i>Sync now</i> this agent has taken up. A request with a number at or below it is not run again, even after a restart.</summary>
    public int SyncHandledId
    {
        get
        {
            lock (_gate)
            {
                return _sync.HandledId;
            }
        }
    }

    /// <summary>Gets what the agent has to tell the server about the <i>Sync now</i> it finished, until the server has no such request waiting any more.</summary>
    public AgentSyncReport? SyncReport
    {
        get
        {
            lock (_gate)
            {
                return _sync.Report;
            }
        }
    }

    /// <summary>Gets the report of the last <i>Sync now</i> this agent finished, for its status page.</summary>
    public AgentSyncReport? LastSyncReport
    {
        get
        {
            lock (_gate)
            {
                return _sync.Last;
            }
        }
    }

    /// <summary>Gets when the agent will next read a machine or a folder: the earliest of its loops. Null when it has nothing to read.</summary>
    public DateTimeOffset? NextExtractionAt
    {
        get
        {
            lock (_gate)
            {
                return _nextRounds.Count == 0 ? null : _nextRounds.Values.Min();
            }
        }
    }

    /// <summary>Gets what the last <i>Connect now</i> pressed on this computer's status page came to; null when none was pressed since the agent started.</summary>
    public ConnectionAttempt? LastConnectAttempt
    {
        get
        {
            lock (_gate)
            {
                return _lastConnectAttempt;
            }
        }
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

    /// <summary>When the loop <paramref name="source"/> next reads; null when it has nothing to read.</summary>
    public DateTimeOffset? NextRoundOf(string source)
    {
        lock (_gate)
        {
            return _nextRounds.TryGetValue(source, out var at) ? at : null;
        }
    }

    public void SetNextRound(string source, DateTimeOffset? at)
    {
        lock (_gate)
        {
            if (at is { } value)
            {
                _nextRounds[source] = value;
            }
            else
            {
                _nextRounds.Remove(source);
            }
        }
    }

    /// <summary>Notes that <i>Sync now</i> number <paramref name="id"/> has been taken up, so a restart does not run it again.</summary>
    public void SyncStarted(int id)
    {
        lock (_gate)
        {
            _sync = new SyncState { HandledId = Math.Max(id, _sync.HandledId), Report = _sync.Report, Last = _sync.Last };
            SaveSync();
        }
    }

    /// <summary>Keeps the report of a finished <i>Sync now</i> until the server has it.</summary>
    public void SyncFinished(AgentSyncReport report)
    {
        lock (_gate)
        {
            _sync = new SyncState { HandledId = Math.Max(report.RequestId, _sync.HandledId), Report = report, Last = report };
            SaveSync();
        }
    }

    /// <summary>Forgets the report when the server no longer has that request waiting (it has taken the report).</summary>
    public void SyncReportAcknowledged(AgentSyncRequest? waiting)
    {
        lock (_gate)
        {
            if (_sync.Report is { } report && (waiting is null || waiting.Id != report.RequestId))
            {
                _sync = new SyncState { HandledId = _sync.HandledId, Report = null, Last = _sync.Last };
                SaveSync();
            }
        }
    }

    /// <summary>Keeps what a <i>Connect now</i> came to, for the status page.</summary>
    public void ConnectAttempted(ConnectionAttempt attempt)
    {
        lock (_gate)
        {
            _lastConnectAttempt = attempt;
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

    private static SyncState LoadSync(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<SyncState>(File.ReadAllText(path), Json) ?? new SyncState() : new SyncState();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new SyncState();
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

    // Called with the gate held.
    private void SaveSync()
    {
        var temporary = _syncPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_sync, Json));
        File.Move(temporary, _syncPath, overwrite: true);
    }

    private sealed class SyncState
    {
        public int HandledId { get; init; }

        public AgentSyncReport? Report { get; init; }

        /// <summary>Gets the last report made, kept for this computer's status page after the server has taken it.</summary>
        public AgentSyncReport? Last { get; init; }
    }
}
