using robeem.Application.Attendance;
using robeem.DataModel;

namespace robeem.Tests.Attendance;

public sealed class ScheduleSequencesTests
{
    [Fact]
    public void WithNoSchedule_TheSequenceIsTheCalendarWeek_MondayToSunday()
    {
        var monday = ScheduleSequences.NumberOf(null, new DateTime(2026, 4, 20));

        for (var day = 20; day <= 26; day++)
        {
            Assert.Equal(monday, ScheduleSequences.NumberOf(null, new DateTime(2026, 4, day)));
        }

        Assert.Equal(monday + 1, ScheduleSequences.NumberOf(null, new DateTime(2026, 4, 27)));
        Assert.Equal(monday - 1, ScheduleSequences.NumberOf(null, new DateTime(2026, 4, 19)));
    }

    [Fact]
    public void TheStandardWeek_IsAWeekFromMonday_AndTheNextWeekIsOneMore_AcrossTheNewYear()
    {
        var standard = new TimeSchedule { CyclePeriod = 7, FirstCycleDay = DayOfWeek.Monday };

        Assert.Equal(ScheduleSequences.NumberOf(standard, new DateTime(2026, 4, 20)), ScheduleSequences.NumberOf(standard, new DateTime(2026, 4, 26)));
        Assert.Equal(ScheduleSequences.NumberOf(standard, new DateTime(2026, 4, 20)) + 1, ScheduleSequences.NumberOf(standard, new DateTime(2026, 4, 27)));
        Assert.Equal(ScheduleSequences.NumberOf(null, new DateTime(2026, 4, 22)), ScheduleSequences.NumberOf(standard, new DateTime(2026, 4, 22)));

        // Monday 2026-12-28 to Sunday 2027-01-03 is one week, the following Monday the next.
        Assert.Equal(ScheduleSequences.NumberOf(standard, new DateTime(2026, 12, 28)), ScheduleSequences.NumberOf(standard, new DateTime(2027, 1, 3)));
        Assert.Equal(ScheduleSequences.NumberOf(standard, new DateTime(2027, 1, 3)) + 1, ScheduleSequences.NumberOf(standard, new DateTime(2027, 1, 4)));
    }

    [Fact]
    public void ARotationOfTwoWeeks_IsOneSequenceFromItsFirstCycleDay_ToItsLast()
    {
        // Cycle day 14 on 2026-04-06, so cycle day 1 is 2026-04-07 and the sequence runs to 2026-04-20.
        var rotation = new TimeSchedule { CyclePeriod = 14, LastScheduleDate = new DateTime(2026, 4, 6), LastScheduleDay = 14 };

        var first = ScheduleSequences.NumberOf(rotation, new DateTime(2026, 4, 7));

        Assert.Equal(first, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 4, 20)));
        Assert.Equal(first, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 4, 14)));
        Assert.Equal(first + 1, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 4, 21)));
        Assert.Equal(first + 1, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 5, 4)));
        Assert.Equal(first + 2, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 5, 5)));
        Assert.Equal(first - 1, ScheduleSequences.NumberOf(rotation, new DateTime(2026, 4, 6)));
    }

    [Fact]
    public void ConsecutiveSequences_AlwaysAlternateInParity_SoTheShadesAlternate()
    {
        var rotation = new TimeSchedule { CyclePeriod = 10, LastScheduleDate = new DateTime(2026, 1, 3), LastScheduleDay = 10 };
        var numbers = Enumerable.Range(0, 400).Select(i => ScheduleSequences.NumberOf(rotation, new DateTime(2026, 1, 4).AddDays(i))).ToList();

        var changes = numbers.Zip(numbers.Skip(1), (a, b) => b - a).Where(d => d != 0).ToList();

        Assert.All(changes, d => Assert.Equal(1, d));
        Assert.Equal(40, numbers.Distinct().Count());
    }
}
