using robeem.Application.HR.Seeding;
using robeem.DataModel;

namespace robeem.Tests.HR;

public sealed class HolidaySeedContributorTests : IDisposable
{
    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task ANewTenant_GetsTheCalendarOf2025_2026And2027_WithTheLunarDatesProvisional_AndARerunAddsNothing()
    {
        await SeedAsync(TestDatabase.TenantA);
        await SeedAsync(TestDatabase.TenantA);

        using var db = _database.CreateContext(TestDatabase.TenantA);
        var holidays = db.PublicHolidays.OrderBy(h => h.Date).ToList();
        Assert.Equal(HolidaySeedContributor.Years.Sum(y => HolidaySeedContributor.Holidays(y).Count), holidays.Count);
        Assert.Equal([2025, 2026, 2027], holidays.Select(h => h.Date.Year).Distinct());
        Assert.Equal(holidays.Count, holidays.Select(h => h.Date).Distinct().Count());

        var in2026 = holidays.Where(h => h.Date.Year == 2026).ToList();
        Assert.Equal(HolidaySeedContributor.Holidays2026().Count, in2026.Count);
        Assert.Equal((false, "Labour Day"), (in2026.Single(h => h.Date == new DateTime(2026, 5, 1)).IsProvisional, in2026.Single(h => h.Date == new DateTime(2026, 5, 1)).Title));
        Assert.Equal(["Eid al-Fitr", "Eid al-Fitr", "Eid al-Fitr"], in2026.Where(h => h.Date >= new DateTime(2026, 3, 20) && h.Date <= new DateTime(2026, 3, 22)).Select(h => h.Title));

        Assert.All(holidays.Where(h => h.Title.StartsWith("Eid", StringComparison.Ordinal) || h.Title is "Ashura" or "Islamic New Year"), h => Assert.True(h.IsProvisional));
        Assert.All(holidays.Where(h => h.Title is "Christmas Day" or "Independence Day" or "Labour Day"), h => Assert.False(h.IsProvisional));
    }

    [Theory]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2027)]
    public void TheFixedHolidays_AreOnTheirDates_EveryYear(int year)
    {
        var days = HolidaySeedContributor.Holidays(year).ToDictionary(h => h.Date, h => h.Name);

        Assert.Equal("New Year's Day", days[new DateTime(year, 1, 1)]);
        Assert.Equal("Armenian Christmas", days[new DateTime(year, 1, 6)]);
        Assert.Equal("Saint Maroun's Day", days[new DateTime(year, 2, 9)]);
        Assert.Equal("Annunciation", days[new DateTime(year, 3, 25)]);
        Assert.Equal("Labour Day", days[new DateTime(year, 5, 1)]);
        Assert.Equal("Martyrs' Day", days[new DateTime(year, 5, 6)]);
        Assert.Equal("Resistance and Liberation Day", days[new DateTime(year, 5, 25)]);
        Assert.Equal("Independence Day", days[new DateTime(year, 11, 22)]);
        Assert.Equal("Christmas Day", days[new DateTime(year, 12, 25)]);
        Assert.StartsWith("Assumption", days[new DateTime(year, 8, 15)], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2027)]
    public void TheEasterHolidays_FollowTheWesternAndOrthodoxEaster_AsComputed(int year)
    {
        var western = WesternEaster(year);
        var orthodox = OrthodoxEaster(year);
        var list = HolidaySeedContributor.Holidays(year);

        Assert.Equal(new[] { western.AddDays(-2), orthodox.AddDays(-2) }.Distinct().Order(), list.Where(h => h.Name.StartsWith("Good Friday", StringComparison.Ordinal)).Select(h => h.Date));
        Assert.Equal([western.AddDays(1)], list.Where(h => h.Name == "Easter Monday").Select(h => h.Date));
    }

    [Fact]
    public void TwoHolidaysOnOneDay_AreOneEntryNamedAfterBoth_AndProvisionalIfEitherIs()
    {
        // In 2027 the Prophet's Birthday is expected on 15 August, the day of the Assumption.
        var day = Assert.Single(HolidaySeedContributor.Holidays(2027), h => h.Date == new DateTime(2027, 8, 15));

        Assert.Equal(("Assumption / Prophet's Birthday (Mawlid)", true), (day.Name, day.Provisional));
        Assert.All(HolidaySeedContributor.Years, y => Assert.Equal(HolidaySeedContributor.Holidays(y).Count, HolidaySeedContributor.Holidays(y).Select(h => h.Date).Distinct().Count()));
    }

    [Fact]
    public void AYearWithNoCalendar_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HolidaySeedContributor.Holidays(2030));
    }

    [Fact]
    public async Task AYearThatHasAHoliday_IsLeftAlone_SoARemovedHolidayIsNeverAddedBack_WhileTheOtherYearsAreFilled()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.PublicHolidays.Add(new PublicHoliday { Date = new DateTime(2027, 1, 1), Title = "Own" });
            await db.SaveChangesAsync();
        }

        await SeedAsync(TestDatabase.TenantA);

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal("Own", Assert.Single(check.PublicHolidays.Where(h => h.Date.Year == 2027)).Title);
        Assert.Equal(HolidaySeedContributor.Holidays(2025).Count, check.PublicHolidays.Count(h => h.Date.Year == 2025));
        Assert.Equal(HolidaySeedContributor.Holidays(2026).Count, check.PublicHolidays.Count(h => h.Date.Year == 2026));
    }

    [Fact]
    public async Task ATenantThatAlreadyHas2026_GetsOnlyTheMissingYears_WithItsOwnEditsKept()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.PublicHolidays.AddRange(HolidaySeedContributor.Holidays2026().Where(h => h.Name != "Labour Day").Select(h => new PublicHoliday { Date = h.Date, Title = h.Name, IsProvisional = h.Provisional }));
            await db.SaveChangesAsync();
        }

        await SeedAsync(TestDatabase.TenantA);
        await SeedAsync(TestDatabase.TenantA);

        using var check = _database.CreateContext(TestDatabase.TenantA);
        Assert.DoesNotContain(check.PublicHolidays.Where(h => h.Date.Year == 2026), h => h.Title == "Labour Day");
        Assert.Equal(HolidaySeedContributor.Holidays(2025).Count, check.PublicHolidays.Count(h => h.Date.Year == 2025));
        Assert.Equal(HolidaySeedContributor.Holidays(2027).Count, check.PublicHolidays.Count(h => h.Date.Year == 2027));
    }

    [Fact]
    public async Task EachTenant_IsSeededOnItsOwn()
    {
        await SeedAsync(TestDatabase.TenantA);
        await SeedAsync(TestDatabase.TenantB);

        using var a = _database.CreateContext(TestDatabase.TenantA);
        using var b = _database.CreateContext(TestDatabase.TenantB);
        Assert.Equal(a.PublicHolidays.Count(), b.PublicHolidays.Count());
        Assert.NotEqual(0, a.PublicHolidays.Count());
    }

    /// <summary>The Western (Gregorian) Easter Sunday, by the anonymous Gregorian algorithm.</summary>
    private static DateTime WesternEaster(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var day = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateTime(year, month, day);
    }

    /// <summary>The Orthodox Easter Sunday as a Gregorian date, by Meeus's Julian algorithm (13 days later in 1900 to 2099).</summary>
    private static DateTime OrthodoxEaster(int year)
    {
        var a = year % 4;
        var b = year % 7;
        var c = year % 19;
        var d = ((19 * c) + 15) % 30;
        var e = ((2 * a) + (4 * b) - d + 34) % 7;
        var month = (d + e + 114) / 31;
        var day = ((d + e + 114) % 31) + 1;
        return new DateTime(year, month, day).AddDays(13);
    }

    private async Task SeedAsync(string tenantId)
    {
        using var db = _database.CreateContext(tenantId);
        await new HolidaySeedContributor().SeedAsync(db, CancellationToken.None);
        await db.SaveChangesAsync();
    }
}
