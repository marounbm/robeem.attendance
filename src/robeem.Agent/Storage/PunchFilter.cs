using robeem.Agent.Drivers;

namespace robeem.Agent.Storage;

/// <summary>
/// A ZKTeco machine can only give its whole log, so the agent decides which punches are new. A punch is new when it has not been taken before
/// (it is not in the machine's <see cref="PunchMemory"/>), whatever its date, and is not older than the machine's retention. A wrong device
/// clock, a clock corrected backwards and punches uploaded late all give punches older than the newest one taken, and they are taken.
/// </summary>
public static class PunchFilter
{
    /// <summary>
    /// How far behind the newest punch a late one was still looked for by the agents that decided by the newest punch taken. Only the upgrade
    /// from such an agent still uses it (<see cref="TakenByTheEarlierRule"/>).
    /// </summary>
    public static readonly TimeSpan LateWindow = TimeSpan.FromDays(1);

    /// <summary>
    /// Picks the new punches of a read. <paramref name="memoryDays"/> is how far back the machine's punches are looked at (0: no limit) and
    /// <paramref name="initialLookbackDays"/> an extra limit for the first read of a machine only (0: none). Nothing is remembered here: the
    /// caller remembers what it has taken once it is safe.
    /// </summary>
    public static Selection SelectNew(IReadOnlyCollection<DevicePunch> read, PunchMemory memory, DateTime now, int memoryDays, int initialLookbackDays)
    {
        var floor = memoryDays > 0 ? now.AddDays(-memoryDays) : DateTime.MinValue;
        if (initialLookbackDays > 0 && now.AddDays(-initialLookbackDays) > floor)
        {
            floor = now.AddDays(-initialLookbackDays);
        }

        var numbered = Number(read);
        var tooOld = numbered.Count(p => p.Time < floor);
        var inside = numbered.Where(p => p.Time >= floor).ToList();
        var fresh = inside.Where(p => !memory.Contains(p.TransactionId)).OrderBy(p => p.Time).ToList();

        return new Selection(fresh, numbered.Count, inside.Count - fresh.Count, tooOld, floor);
    }

    /// <summary>
    /// What to remember when an agent that decided by the newest punch taken is replaced, so the punches it already delivered are not all sent
    /// again: the ids it kept, and every punch of the log older than its cutoff, which it had taken in an earlier read. Not those it skipped: a
    /// punch that sits in the log after one more than a day newer than itself arrived late, and the earlier rule dropped it without a word.
    /// (A punch that was taken after all and is read as skipped is sent again; the server recognises it.)
    /// </summary>
    public static IReadOnlyList<DevicePunch> TakenByTheEarlierRule(IReadOnlyCollection<DevicePunch> read, DateTime highWater, IReadOnlyDictionary<string, DateTime> sent)
    {
        var cutoff = highWater - LateWindow;
        var taken = new List<DevicePunch>();
        var newest = DateTime.MinValue;
        foreach (var punch in Number(read))
        {
            var late = newest != DateTime.MinValue && punch.Time < newest - LateWindow;
            newest = punch.Time > newest ? punch.Time : newest;
            if (sent.ContainsKey(punch.TransactionId) || (punch.Time < cutoff && !late))
            {
                taken.Add(punch);
            }
        }

        return taken;
    }

    /// <summary>
    /// Numbers the identical punches of a log in the order the machine holds them: the first keeps the id it always had, the next ones are
    /// told apart by <see cref="DevicePunch.Occurrence"/>. A log only ever grows at its end, so the same punch is the same number at every read.
    /// </summary>
    public static IReadOnlyList<DevicePunch> Number(IReadOnlyCollection<DevicePunch> read)
    {
        var numbered = new List<DevicePunch>(read.Count);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var punch in read)
        {
            var key = (punch with { Occurrence = 1 }).TransactionId;
            seen[key] = seen.GetValueOrDefault(key) + 1;
            numbered.Add(punch with { Occurrence = seen[key] });
        }

        return numbered;
    }

    /// <summary>What a read held: the punches to send (oldest first), and how many it left out and why.</summary>
    /// <param name="New">The punches not taken before.</param>
    /// <param name="Read">How many punches the machine gave.</param>
    /// <param name="AlreadyTaken">How many were left out because they were taken before.</param>
    /// <param name="TooOld">How many were left out because they are older than <paramref name="Floor"/>.</param>
    /// <param name="Floor">The time before which a punch is not taken.</param>
    public sealed record Selection(IReadOnlyList<DevicePunch> New, int Read, int AlreadyTaken, int TooOld, DateTime Floor);
}
