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

        // Every punch the machine holds is a punch, even one identical to another (same user, second and type): it is numbered, not dropped.
        var fresh = Number(read)
            .Where(p => p.Time >= cutoff && !sent.ContainsKey(p.TransactionId))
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

    /// <summary>
    /// Numbers the identical punches of a log in the order the machine holds them: the first keeps the id it always had, the next ones are
    /// told apart by <see cref="DevicePunch.Occurrence"/>. A log only ever grows at its end, so the same punch is the same number at every read.
    /// </summary>
    private static IEnumerable<DevicePunch> Number(IReadOnlyCollection<DevicePunch> read)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var punch in read)
        {
            var key = (punch with { Occurrence = 1 }).TransactionId;
            seen[key] = seen.GetValueOrDefault(key) + 1;
            yield return punch with { Occurrence = seen[key] };
        }
    }

    /// <summary>The punches to send, the new newest time and the ids to remember.</summary>
    public sealed record Selection(IReadOnlyList<DevicePunch> New, DateTime? HighWater, Dictionary<string, DateTime> Sent);
}
