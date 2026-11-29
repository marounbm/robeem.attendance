using Microsoft.EntityFrameworkCore;
using robeem.Application.Persistence;
using robeem.Application.Seeding;
using robeem.DataModel;

namespace robeem.Application.HR.Seeding;

/// <summary>
/// Gives a tenant the Lebanese public holidays of 2025, 2026 and 2027, so the calendar is not empty. Each year is added only while the tenant
/// has no holiday at all in that year, so a holiday an administrator removes, moves or renames is never put back; a tenant that removes a whole
/// year gets it again at the next start. Other years are added on the Holidays screen.
/// </summary>
/// <remarks>
/// The dates are the expected ones, not read from the official decree: the Islamic holidays follow the moon and are marked
/// provisional ("to be confirmed") until HR clears the flag. The Easter dates are computed from the Western and Orthodox calendars.
/// Verify the list against the Banque du Liban circular.
/// </remarks>
public sealed class HolidaySeedContributor : ISeedContributor
{
    /// <summary>Gets the years the seed has a calendar for.</summary>
    public static IReadOnlyList<int> Years { get; } = [2025, 2026, 2027];

    public int Order => 110;

    /// <summary>Gets the 2026 list: one entry per day.</summary>
    public static IReadOnlyList<(DateTime Date, string Name, bool Provisional)> Holidays2026() => Holidays(2026);

    /// <summary>
    /// Gets the list of one of <see cref="Years"/>: one entry per day, in date order. Two holidays on one day are one entry named after both
    /// (provisional when either is), because a day has one holiday.
    /// </summary>
    public static IReadOnlyList<(DateTime Date, string Name, bool Provisional)> Holidays(int year)
    {
        var list = new List<(DateTime Date, string Name, bool Provisional)>();

        void Add(string name, bool provisional, params (int Month, int Day)[] days)
        {
            foreach (var (month, day) in days)
            {
                list.Add((new DateTime(year, month, day), name, provisional));
            }
        }

        // The fixed dates: the same every year.
        Add("New Year's Day", false, (1, 1));
        Add("Armenian Christmas", false, (1, 6));
        Add("Saint Maroun's Day", false, (2, 9));
        Add("Annunciation", false, (3, 25));
        Add("Labour Day", false, (5, 1));
        Add("Martyrs' Day", false, (5, 6));
        Add("Resistance and Liberation Day", false, (5, 25));
        Add("Assumption", false, (8, 15));
        Add("Independence Day", false, (11, 22));
        Add("Christmas Day", false, (12, 25));

        // Easter, and the Islamic holidays that follow the moon (provisional), by year.
        switch (year)
        {
            case 2025:
                Add("Eid al-Fitr", true, (3, 30), (3, 31), (4, 1));
                Add("Good Friday (Western and Orthodox)", false, (4, 18));
                Add("Easter Monday", true, (4, 21));
                Add("Eid al-Adha", true, (6, 6), (6, 7));
                Add("Islamic New Year", true, (6, 26));
                Add("Ashura", true, (7, 5));
                Add("Prophet's Birthday (Mawlid)", true, (9, 4));
                break;
            case 2026:
                Add("Eid al-Fitr", true, (3, 20), (3, 21), (3, 22));
                Add("Good Friday (Western)", false, (4, 3));
                Add("Easter Monday", true, (4, 6));
                Add("Good Friday (Orthodox)", false, (4, 10));
                Add("Eid al-Adha", true, (5, 27), (5, 28));
                Add("Islamic New Year", true, (6, 16));
                Add("Ashura", true, (6, 25));
                Add("Prophet's Birthday (Mawlid)", true, (8, 25));
                break;
            case 2027:
                Add("Eid al-Fitr", true, (3, 9), (3, 10), (3, 11));
                Add("Good Friday (Western)", false, (3, 26));
                Add("Easter Monday", true, (3, 29));
                Add("Good Friday (Orthodox)", false, (4, 30));
                Add("Eid al-Adha", true, (5, 16), (5, 17));
                Add("Islamic New Year", true, (6, 6));
                Add("Ashura", true, (6, 15));
                Add("Prophet's Birthday (Mawlid)", true, (8, 15));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(year), year, "There is no seeded calendar for this year.");
        }

        return list
            .GroupBy(h => h.Date)
            .Select(g => (g.Key, string.Join(" / ", g.Select(h => h.Name)), g.Any(h => h.Provisional)))
            .OrderBy(h => h.Key)
            .ToList();
    }

    public async Task SeedAsync(IRobeemDbContext db, CancellationToken cancellationToken)
    {
        foreach (var year in Years)
        {
            var first = new DateTime(year, 1, 1);
            var next = first.AddYears(1);
            if (await db.PublicHolidays.AnyAsync(h => h.Date >= first && h.Date < next, cancellationToken))
            {
                continue;
            }

            db.PublicHolidays.AddRange(Holidays(year).Select(h => new PublicHoliday { Date = h.Date, Title = h.Name, IsProvisional = h.Provisional }));
        }
    }
}
