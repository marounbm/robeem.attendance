using robeem.Agent.Drivers;

namespace robeem.Agent.Storage;

/// <summary>
/// A ZKTeco machine can only give its whole log, so the agent decides which punches are new. A punch is new when it is no older than a
/// day before the newest one already taken and has not been taken before; on the first read, when it is within the initial look-back.
/// </summary>
public static class PunchFilter
{
    /// <summary>How far behind the newest punch a late one is still looked for.</summary>
    public static readonly TimeSpan LateWindow = TimeSpan.FromDays(1);

    public static Selection SelectNew(IReadOnlyCollection<DevicePunch> read, DateTime? highWater, IReadOnlyDictionary<string, DateTime> sent, DateTime now, int initialLookbackDays)
    {
        var cutoff = highWater is { } known
            ? known - LateWindow
            : initialLookbackDays > 0 ? now.AddDays(-initialLookbackDays) : DateTime.MinValue;

        var fresh = read
            .Where(p => p.Time >= cutoff && !sent.ContainsKey(p.TransactionId))
            .GroupBy(p => p.TransactionId)
            .Select(g => g.First())
            .OrderBy(p => p.Time)
            .ToList();

        var newest = fresh.Count > 0 ? fresh[^1].Time : (DateTime?)null;
        var mark = newest is { } n && (highWater is not { } h || n > h) ? n : highWater;

        // Only the ids that could still come back are kept: the rest are older than any read will look.
        var keepFrom = (mark ?? now) - LateWindow;
        var kept = sent.Where(s => s.Value >= keepFrom).ToDictionary(s => s.Key, s => s.Value);
        foreach (var punch in fresh.Where(p => p.Time >= keepFrom))
        {
            kept[punch.TransactionId] = punch.Time;
        }

        return new Selection(fresh, mark, kept);
    }

    /// <summary>The punches to send, the new newest time and the ids to remember.</summary>
    public sealed record Selection(IReadOnlyList<DevicePunch> New, DateTime? HighWater, Dictionary<string, DateTime> Sent);
}
