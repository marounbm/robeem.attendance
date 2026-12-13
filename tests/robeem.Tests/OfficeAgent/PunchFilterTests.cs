using System.Globalization;
using robeem.Agent.Drivers;
using robeem.Agent.Storage;

namespace robeem.Tests.OfficeAgent;

/// <summary>A machine gives its whole log every time: the agent must send each punch once.</summary>
public sealed class PunchFilterTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0);

    [Fact]
    public void TheFirstRead_TakesWhatIsInsideTheLookback_AndRemembersIt()
    {
        var read = new[] { Punch("1", Now.AddDays(-100)), Punch("1", Now.AddDays(-10)), Punch("2", Now.AddHours(-1)) };

        var selection = PunchFilter.SelectNew(read, null, new Dictionary<string, DateTime>(), Now, 90);

        Assert.Equal(2, selection.New.Count);
        Assert.Equal(Now.AddHours(-1), selection.HighWater);

        // Only a punch a later read could still offer is remembered: the one from ten days ago is older than any read looks.
        Assert.Equal(["2"], selection.New.Where(p => selection.Sent.ContainsKey(p.TransactionId)).Select(p => p.UserId));
    }

    [Fact]
    public void ALookbackOfZero_TakesEverything()
    {
        var read = new[] { Punch("1", Now.AddYears(-3)), Punch("1", Now.AddHours(-1)) };

        Assert.Equal(2, PunchFilter.SelectNew(read, null, new Dictionary<string, DateTime>(), Now, 0).New.Count);
    }

    [Fact]
    public void AnotherReadOfTheSameLog_TakesNothing_AndOneNewPunchIsTakenAlone()
    {
        var log = new List<DevicePunch> { Punch("1", Now.AddHours(-5)), Punch("2", Now.AddHours(-4)) };
        var first = PunchFilter.SelectNew(log, null, new Dictionary<string, DateTime>(), Now, 90);

        var again = PunchFilter.SelectNew(log, first.HighWater, first.Sent, Now, 90);
        log.Add(Punch("3", Now.AddHours(-1)));
        var withNew = PunchFilter.SelectNew(log, again.HighWater, again.Sent, Now, 90);

        Assert.Empty(again.New);
        Assert.Equal("3", Assert.Single(withNew.New).UserId);
        Assert.Equal(Now.AddHours(-1), withNew.HighWater);
    }

    [Fact]
    public void ALatePunch_AnHourBehindTheNewest_IsStillTaken_ButOneOlderThanADayIsNot()
    {
        var first = PunchFilter.SelectNew([Punch("1", Now.AddHours(-1))], null, new Dictionary<string, DateTime>(), Now, 90);
        var read = new[] { Punch("1", Now.AddHours(-1)), Punch("2", Now.AddHours(-3)), Punch("3", Now.AddDays(-2)) };

        var selection = PunchFilter.SelectNew(read, first.HighWater, first.Sent, Now, 90);

        Assert.Equal("2", Assert.Single(selection.New).UserId);
        Assert.Equal(Now.AddHours(-1), selection.HighWater);
    }

    [Fact]
    public void TheRememberedIdsStayBounded()
    {
        var read = new[] { Punch("1", Now.AddHours(-2)) };
        var old = new Dictionary<string, DateTime> { ["ancient"] = Now.AddDays(-30) };

        var selection = PunchFilter.SelectNew(read, Now.AddHours(-3), old, Now, 90);

        Assert.Single(selection.New);
        Assert.DoesNotContain("ancient", selection.Sent.Keys);
    }

    [Fact]
    public void IdenticalPunches_AreEachTaken_NoneIsDropped_AndEachHasAnIdOfItsOwn()
    {
        // Two check-ins and two check-outs, each pair with the same user, second and type (a simulator, or a quick double tap).
        var at8 = new DateTime(2026, 12, 13, 8, 0, 0);
        var at18 = new DateTime(2026, 12, 13, 18, 0, 0);
        var log = new List<DevicePunch> { Punch("500001", at8, "IN"), Punch("500001", at8, "IN"), Punch("500001", at18, "OUT"), Punch("500001", at18, "OUT") };

        var first = PunchFilter.SelectNew(log, null, new Dictionary<string, DateTime>(), Now, 0);

        Assert.Equal(4, first.New.Count);
        Assert.Equal(4, first.New.Select(p => p.TransactionId).Distinct().Count());
        Assert.Equal(["500001-20261213080000-IN", "500001-20261213080000-IN#2", "500001-20261213180000-OUT", "500001-20261213180000-OUT#2"], first.New.Select(p => p.TransactionId));

        // The machine gives the whole log again: nothing is taken twice.
        Assert.Empty(PunchFilter.SelectNew(log, first.HighWater, first.Sent, Now, 0).New);
    }

    [Fact]
    public void ARepeatedPunchThatWasCollapsedBefore_IsTakenOnTheNextRead_AndAThirdOneAloneAfterThat()
    {
        // Before identical punches were numbered, only the first of a pair was ever sent (its id has no number).
        var at = Now.AddHours(-2);
        var sentBefore = new Dictionary<string, DateTime> { [Punch("7", at, "IN").TransactionId] = at };
        var log = new List<DevicePunch> { Punch("7", at, "IN"), Punch("7", at, "IN") };

        var next = PunchFilter.SelectNew(log, at, sentBefore, Now, 90);
        log.Add(Punch("7", at, "IN"));
        var later = PunchFilter.SelectNew(log, next.HighWater, next.Sent, Now, 90);

        Assert.Equal(["7-" + at.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-IN#2"], next.New.Select(p => p.TransactionId));
        Assert.Equal(3, Assert.Single(later.New).Occurrence);
    }

    [Fact]
    public void ThePunchesAreSentOldestFirst_AndTheTransactionIdIsTheSameEveryRead()
    {
        var a = Punch("5", Now.AddHours(-1), "IN");
        var b = Punch("5", Now.AddHours(-1), "IN");

        var selection = PunchFilter.SelectNew([Punch("6", Now.AddHours(-1)), Punch("5", Now.AddHours(-3))], null, new Dictionary<string, DateTime>(), Now, 90);

        Assert.Equal(a.TransactionId, b.TransactionId);
        Assert.Equal(["5", "6"], selection.New.Select(p => p.UserId));
    }

    private static DevicePunch Punch(string user, DateTime time, string? type = null) => new(user, time, type);
}
