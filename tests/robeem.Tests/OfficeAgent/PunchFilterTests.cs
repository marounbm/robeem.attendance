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
    public void TheSamePunchTwiceInOneRead_IsTakenOnce_AndTheRememberedIdsStayBounded()
    {
        var read = new[] { Punch("1", Now.AddHours(-2)), Punch("1", Now.AddHours(-2)) };
        var old = new Dictionary<string, DateTime> { ["ancient"] = Now.AddDays(-30) };

        var selection = PunchFilter.SelectNew(read, Now.AddHours(-3), old, Now, 90);

        Assert.Single(selection.New);
        Assert.DoesNotContain("ancient", selection.Sent.Keys);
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
