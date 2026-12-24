using System.Globalization;
using robeem.Agent.Drivers;
using robeem.Agent.Storage;

namespace robeem.Tests.OfficeAgent;

/// <summary>A machine gives its whole log every time: the agent must send each punch once, whatever its date.</summary>
public sealed class PunchFilterTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-punch-filter-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void TheFirstRead_TakesWhatIsInsideTheLookback_AndLeavesTheRestOutLoudly()
    {
        var memory = Memory();
        var read = new[] { Punch("1", Now.AddDays(-100)), Punch("1", Now.AddDays(-10)), Punch("2", Now.AddHours(-1)) };

        var selection = PunchFilter.SelectNew(read, memory, Now, 0, 90);

        Assert.Equal(2, selection.New.Count);
        Assert.Equal((3, 0, 1), (selection.Read, selection.AlreadyTaken, selection.TooOld));
        Assert.Equal(Now.AddDays(-90), selection.Floor);
    }

    [Fact]
    public void ALookbackOfZeroWithNoMemoryLimit_TakesEverything()
    {
        var read = new[] { Punch("1", Now.AddYears(-3)), Punch("1", Now.AddHours(-1)) };

        Assert.Equal(2, PunchFilter.SelectNew(read, Memory(), Now, 0, 0).New.Count);
    }

    [Fact]
    public void ARetentionOfADevice_IsHowFarBackItsPunchesAreTaken_AndTheFirstReadsLookbackOnlyNarrowsIt()
    {
        var read = new[] { Punch("1", Now.AddDays(-40)), Punch("2", Now.AddDays(-5)) };

        var thirtyDays = PunchFilter.SelectNew(read, Memory(), Now, 30, 0);
        var firstReadOfTenDays = PunchFilter.SelectNew(read, Memory(), Now, 365, 10);

        Assert.Equal(("2", 1), (Assert.Single(thirtyDays.New).UserId, thirtyDays.TooOld));
        Assert.Equal(("2", 1), (Assert.Single(firstReadOfTenDays.New).UserId, firstReadOfTenDays.TooOld));
        Assert.Equal(Now.AddDays(-30), thirtyDays.Floor);
        Assert.Equal(Now.AddDays(-10), firstReadOfTenDays.Floor);
    }

    [Fact]
    public void RereadingTheSameLog_TakesNothing_AndOneNewPunchIsTakenAlone()
    {
        var memory = Memory();
        var log = new List<DevicePunch> { Punch("1", Now.AddHours(-5)), Punch("2", Now.AddHours(-4)) };
        Take(memory, PunchFilter.SelectNew(log, memory, Now, 0, 90));

        var again = PunchFilter.SelectNew(log, memory, Now, 0, 0);
        log.Add(Punch("3", Now.AddHours(-1)));
        var withNew = PunchFilter.SelectNew(log, memory, Now, 0, 0);

        Assert.Empty(again.New);
        Assert.Equal((2, 2), (again.Read, again.AlreadyTaken));
        Assert.Equal("3", Assert.Single(withNew.New).UserId);
        Assert.Equal(2, withNew.AlreadyTaken);
    }

    [Fact]
    public void ABackDatedPunch_ArrivingAfterANewerOne_IsTakenOnce_WhateverItsDate()
    {
        var memory = Memory();
        var log = new List<DevicePunch> { Punch("1001", Now.AddHours(-1), "IN") };
        Take(memory, PunchFilter.SelectNew(log, memory, Now, 0, 0));

        // The machine's clock was wrong, or a punch was uploaded late: months before the newest punch taken.
        log.Add(Punch("1001", new DateTime(2026, 5, 5, 8, 0, 0), "IN"));
        log.Add(Punch("22001", new DateTime(2026, 5, 5, 8, 0, 0), "IN"));
        var late = PunchFilter.SelectNew(log, memory, Now, 0, 0);
        Take(memory, late);
        var again = PunchFilter.SelectNew(log, memory, Now, 0, 0);

        Assert.Equal(["1001", "22001"], late.New.Select(p => p.UserId));
        Assert.Empty(again.New);
        Assert.Equal(3, again.AlreadyTaken);
    }

    [Fact]
    public void TheSameUserAndTime_WithDifferentStates_AreTwoPunches()
    {
        var at = new DateTime(2026, 5, 5, 8, 0, 0);
        var log = new[] { Punch("1001", at, "IN"), Punch("1001", at, "OUT") };

        var selection = PunchFilter.SelectNew(log, Memory(), Now, 0, 0);

        Assert.Equal(["IN", "OUT"], selection.New.Select(p => p.Type));
        Assert.Equal(2, selection.New.Select(p => p.TransactionId).Distinct().Count());
    }

    [Fact]
    public void WhatWasTaken_IsRemembered_AfterTheAgentRestarts()
    {
        var log = new List<DevicePunch> { Punch("1", Now.AddHours(-5)), Punch("2", new DateTime(2026, 5, 5, 8, 0, 0)) };
        var memory = Memory();
        Take(memory, PunchFilter.SelectNew(log, memory, Now, 0, 0));

        var afterRestart = new PunchMemoryStore(_folder).Get(7);
        var selection = PunchFilter.SelectNew(log, afterRestart, Now, 0, 0);

        Assert.True(afterRestart.Exists);
        Assert.Equal(2, afterRestart.Count);
        Assert.Empty(selection.New);
    }

    [Fact]
    public void AMemoryCutOffByAPowerFailure_KeepsEveryCompletePunch_AndTakesTheRestAgain()
    {
        var log = new[] { Punch("1", Now.AddHours(-5)), Punch("2", Now.AddHours(-4)) };
        var memory = Memory();
        Take(memory, PunchFilter.SelectNew(log, memory, Now, 0, 0));
        var path = Path.Combine(_folder, "punches-7.bin");
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..^4]);

        var selection = PunchFilter.SelectNew(log, new PunchMemoryStore(_folder).Get(7), Now, 0, 0);

        Assert.Equal("2", Assert.Single(selection.New).UserId);
    }

    [Fact]
    public void AFileThatIsNotAMemory_IsSetAside_AndTheMemoryStartsAgain()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "punches-7.bin"), "not a memory");

        var memory = Memory();

        Assert.False(memory.Exists);
        Assert.True(File.Exists(Path.Combine(_folder, "punches-7.bin.unreadable")));
    }

    [Fact]
    public void ThePunchesOfTheMemoryBeyondTheRetention_AreForgotten_AndTheFileStaysBounded()
    {
        var memory = Memory();
        var log = new[] { Punch("1", Now.AddDays(-20)), Punch("2", Now.AddDays(-2)) };
        Take(memory, PunchFilter.SelectNew(log, memory, Now, 0, 0));

        var forgotten = memory.PruneIfDue(Now, Now.AddDays(-10));
        var again = memory.PruneIfDue(Now, Now.AddDays(-10));

        Assert.Equal((1, 0), (forgotten, again));
        Assert.Equal(1, new PunchMemoryStore(_folder).Get(7).Count);
        Assert.Equal(5 + 12, new FileInfo(Path.Combine(_folder, "punches-7.bin")).Length);
    }

    [Fact]
    public void IdenticalPunches_AreEachTaken_NoneIsDropped_AndEachHasAnIdOfItsOwn()
    {
        // Two check-ins and two check-outs, each pair with the same user, second and type (a simulator, or a quick double tap).
        var at8 = new DateTime(2026, 12, 13, 8, 0, 0);
        var at18 = new DateTime(2026, 12, 13, 18, 0, 0);
        var log = new List<DevicePunch> { Punch("500001", at8, "IN"), Punch("500001", at8, "IN"), Punch("500001", at18, "OUT"), Punch("500001", at18, "OUT") };
        var memory = Memory();

        var first = PunchFilter.SelectNew(log, memory, Now, 0, 0);
        Take(memory, first);

        Assert.Equal(4, first.New.Count);
        Assert.Equal(["500001-20261213080000-IN", "500001-20261213080000-IN#2", "500001-20261213180000-OUT", "500001-20261213180000-OUT#2"], first.New.Select(p => p.TransactionId));

        // The machine gives the whole log again: nothing is taken twice.
        Assert.Empty(PunchFilter.SelectNew(log, memory, Now, 0, 0).New);
    }

    [Fact]
    public void ARepeatedPunchThatWasCollapsedBefore_IsTakenOnTheNextRead_AndAThirdOneAloneAfterThat()
    {
        // Before identical punches were numbered, only the first of a pair was ever sent (its id has no number).
        var at = Now.AddHours(-2);
        var memory = Memory();
        memory.Add([(Punch("7", at, "IN").TransactionId, at)]);
        var log = new List<DevicePunch> { Punch("7", at, "IN"), Punch("7", at, "IN") };

        var next = PunchFilter.SelectNew(log, memory, Now, 0, 0);
        Take(memory, next);
        log.Add(Punch("7", at, "IN"));
        var later = PunchFilter.SelectNew(log, memory, Now, 0, 0);

        Assert.Equal(["7-" + at.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-IN#2"], next.New.Select(p => p.TransactionId));
        Assert.Equal(3, Assert.Single(later.New).Occurrence);
    }

    [Fact]
    public void ThePunchesAreSentOldestFirst_AndTheTransactionIdIsTheSameEveryRead()
    {
        var a = Punch("5", Now.AddHours(-1), "IN");
        var b = Punch("5", Now.AddHours(-1), "IN");

        var selection = PunchFilter.SelectNew([Punch("6", Now.AddHours(-1)), Punch("5", Now.AddHours(-3))], Memory(), Now, 0, 90);

        Assert.Equal(a.TransactionId, b.TransactionId);
        Assert.Equal(["5", "6"], selection.New.Select(p => p.UserId));
    }

    [Fact]
    public void TheUpgrade_RemembersWhatTheEarlierRuleDelivered_AndOnlyTheSkippedPunchesAreSentAgain()
    {
        var newest = Now.AddHours(-1);
        var recent = Punch("1", Now.AddHours(-3));
        var delivered = Punch("2", Now.AddDays(-40));        // taken in an earlier read, long before the newest
        var skipped = Punch("3", new DateTime(2026, 5, 5, 8, 0, 0)); // arrived after the newest, months behind it: dropped by the earlier rule
        var last = Punch("4", newest);
        var log = new[] { delivered, recent, last, skipped };
        var sent = new Dictionary<string, DateTime> { [recent.TransactionId] = recent.Time, [last.TransactionId] = last.Time };

        var memory = Memory();
        memory.Add(PunchFilter.TakenByTheEarlierRule(log, newest, sent).Select(p => (p.TransactionId, p.Time)));
        var selection = PunchFilter.SelectNew(log, memory, Now, 0, 0);

        Assert.Equal("3", Assert.Single(selection.New).UserId);
        Assert.Equal(3, selection.AlreadyTaken);
    }

    private static DevicePunch Punch(string user, DateTime time, string? type = null) => new(user, time, type);

    private static void Take(PunchMemory memory, PunchFilter.Selection selection) => memory.Add(selection.New.Select(p => (p.TransactionId, p.Time)));

    private PunchMemory Memory() => new PunchMemoryStore(_folder).Get(7);
}
