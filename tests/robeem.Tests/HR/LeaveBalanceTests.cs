using Microsoft.Extensions.Logging.Abstractions;
using robeem.Application.HR.Employees;
using robeem.Application.HR.Leaves;
using robeem.Application.HR.Seeding;
using robeem.Application.Seeding;
using robeem.Contracts.HR.Employees;
using robeem.DataModel;
using robeem.Infrastructure.Seeding;

namespace robeem.Tests.HR;

public sealed class LeaveBalanceTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly int _ada;
    private readonly int _ben;

    public LeaveBalanceTests()
    {
        using var seed = _database.CreateContext(TestDatabase.TenantA);
        new SeedDataRunner(seed, new ISeedContributor[] { new HrSeedContributor() }, NullLogger<SeedDataRunner>.Instance).RunAsync(CancellationToken.None).GetAwaiter().GetResult();

        using var db = _database.CreateContext(TestDatabase.TenantA);
        var ada = new Profile { EmployeeNumber = "E-1", FirstName = "Ada", LastName = "Lovelace", Title = "Ada Lovelace", AnnualLeaveDays = 21 };
        var ben = new Profile { EmployeeNumber = "E-2", FirstName = "Ben", LastName = "Franklin", Title = "Ben Franklin" };
        db.AddRange(ada, ben);
        db.SaveChanges();

        // Ada works the Standard Week (Monday to Friday); Ben is on no schedule.
        var schedule = db.TimeSchedules.Single();
        var team = db.TimeScheduleTeams.Single(t => t.AllInclusive);
        db.TimeScheduleEmployees.Add(new TimeScheduleEmployee { TimeScheduleId = schedule.Id, TeamId = team.Id, EmployeeId = ada.Id });
        db.SaveChanges();
        (_ada, _ben) = (ada.Id, ben.Id);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public void AWholeDayLeave_CountsOnlyItsDaysInTheYear_AndOnlyTheWorkingOnes()
    {
        var leave = Leave(_ada, "Annual", new DateTime(2025, 12, 29), new DateTime(2026, 1, 2));

        Assert.Equal(2m, LeaveBalanceCalculator.DaysIn(leave, 2026, _ => true));
        Assert.Equal(3m, LeaveBalanceCalculator.DaysIn(leave, 2025, _ => true));
        Assert.Equal(0m, LeaveBalanceCalculator.DaysIn(leave, 2027, _ => true));

        // Friday 2026-08-07 to Monday 2026-08-10, with the weekend off.
        var weekend = Leave(_ada, "Annual", new DateTime(2026, 8, 7), new DateTime(2026, 8, 10));
        Assert.Equal(2m, LeaveBalanceCalculator.DaysIn(weekend, 2026, d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)));
    }

    [Theory]
    [InlineData("09:00", "13:00", 0.5)]
    [InlineData("08:00", "18:00", 1.0)]
    [InlineData("10:00", "10:30", 0.06)]
    public void APartDayLeave_CountsItsHoursOutOfAWorkingDay_AtMostOneDay(string from, string to, double expected)
    {
        var leave = Leave(_ada, "Annual", new DateTime(2026, 8, 3), new DateTime(2026, 8, 3), part: (from, to));

        Assert.Equal(expected, (double)LeaveBalanceCalculator.DaysIn(leave, 2026, _ => true), 10);
        Assert.Equal(0m, LeaveBalanceCalculator.DaysIn(leave, 2025, _ => true));
        Assert.Equal(0m, LeaveBalanceCalculator.DaysIn(leave, 2026, _ => false));
    }

    [Fact]
    public async Task TheBalance_TakesOnlyAnnualLeaveFromTheAllowance_CountsWorkingDays_AndSkipsHolidays()
    {
        Add(Leave(_ada, "Annual", new DateTime(2026, 8, 3), new DateTime(2026, 8, 10)));
        Add(Leave(_ada, "Annual", new DateTime(2025, 8, 4), new DateTime(2025, 8, 8)));
        Add(Leave(_ada, "Sick", new DateTime(2026, 9, 1), new DateTime(2026, 9, 1)));
        Add(new PublicHoliday { Date = new DateTime(2026, 8, 5), Title = "Holiday" });

        var ada = (await Service().GetAsync(_ada, 2026, CancellationToken.None))!;

        // Monday 3 to Monday 10 August: Mon to Fri and the next Monday are six working days, minus Wednesday's holiday.
        Assert.Equal((2026, 21m, 5m, 16m, 1m), (ada.Year, ada.AllowedDays, ada.TakenDays, ada.RemainingDays, ada.OtherLeaveDays));
        Assert.Equal(("Ada Lovelace", "E-1"), (ada.EmployeeName, ada.EmployeeNumber));
    }

    [Fact]
    public async Task AnEmployeeOnNoSchedule_HasEveryDayCounted_AndNoRemainingWithoutAnAllowance()
    {
        // Saturday and Sunday: Ben has no roster to say they are days off.
        Add(Leave(_ben, "Annual", new DateTime(2026, 8, 8), new DateTime(2026, 8, 9)));

        var ben = (await Service().GetAsync(_ben, 2026, CancellationToken.None))!;

        Assert.Equal(2m, ben.TakenDays);
        Assert.Null(ben.AllowedDays);
        Assert.Null(ben.RemainingDays);
    }

    [Fact]
    public async Task MoreLeaveThanTheAllowance_LeavesANegativeBalance()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.Profiles.Single(p => p.Id == _ada).AnnualLeaveDays = 3;
            db.SaveChanges();
        }

        Add(Leave(_ada, "Annual", new DateTime(2026, 8, 3), new DateTime(2026, 8, 7)));

        Assert.Equal(-2m, (await Service().GetAsync(_ada, 2026, CancellationToken.None))!.RemainingDays);
    }

    [Fact]
    public async Task TheList_IsPagedAndSearched_LeavesOutInactiveEmployees_AndAnswersTheLastPagePastTheEnd()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.Add(new Profile { EmployeeNumber = "E-3", FirstName = "Cy", LastName = "Young", Title = "Cy Young", IsActive = false });
            db.SaveChanges();
        }

        var all = await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 20), CancellationToken.None);
        Assert.Equal(["Ada Lovelace", "Ben Franklin"], all.Items.Select(i => i.EmployeeName));
        Assert.Equal(2, all.Total);

        Assert.Equal(3, (await Service().ListAsync(new LeaveBalanceFilter(2026, null, true, 1, 20), CancellationToken.None)).Total);
        Assert.Equal(["E-1"], (await Service().ListAsync(new LeaveBalanceFilter(2026, " LOVE ", false, 1, 20), CancellationToken.None)).Items.Select(i => i.EmployeeNumber));

        // Pages together are the whole list once, in order; a page past the end is the last page.
        var first = await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 1), CancellationToken.None);
        var second = await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 2, 1), CancellationToken.None);
        var past = await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 9, 1), CancellationToken.None);
        Assert.Equal(["E-1", "E-2"], first.Items.Concat(second.Items).Select(i => i.EmployeeNumber));
        Assert.Equal((2, "E-2"), (past.Page, Assert.Single(past.Items).EmployeeNumber));
        Assert.Equal(200, (await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 9999), CancellationToken.None)).PageSize);
    }

    [Fact]
    public async Task TheList_ForAManager_HoldsOnlyTheirDirectReports_AndOneEmployeeWhenAsked()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.Profiles.Single(p => p.Id == _ben).ManagerId = _ada;
            db.SaveChanges();
        }

        Add(Leave(_ben, "Annual", new DateTime(2026, 8, 8), new DateTime(2026, 8, 9)));

        var team = await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 20, _ada), CancellationToken.None);
        var item = Assert.Single(team.Items);
        Assert.Equal((_ben, 2m, 1), (item.EmployeeId, item.TakenDays, team.Total));

        Assert.Empty((await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 20, _ben), CancellationToken.None)).Items);
        Assert.Empty((await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 20, _ada, _ada), CancellationToken.None)).Items);
        Assert.Equal([_ada], (await Service().ListAsync(new LeaveBalanceFilter(2026, null, false, 1, 20, null, _ada), CancellationToken.None)).Items.Select(i => i.EmployeeId));
    }

    [Fact]
    public async Task AnEmployeeWhoDoesNotExist_HasNoBalance()
    {
        Assert.Null(await Service().GetAsync(99999, 2026, CancellationToken.None));
    }

    [Fact]
    public async Task TheAllowance_IsSavedOnTheEmployee_InWholeOrHalfDays_AndRefusedOtherwise()
    {
        var service = new EmployeeService(_database.CreateContext(TestDatabase.TenantA));
        var input = (await service.GetAsync(_ada, CancellationToken.None))!;
        Assert.Equal(21m, input.AnnualLeaveDays);

        input.AnnualLeaveDays = 22.5m;
        Assert.True((await service.UpdateAsync(_ada, input, CancellationToken.None)).Succeeded);
        Assert.Equal(22.5m, (await new EmployeeService(_database.CreateContext(TestDatabase.TenantA)).GetAsync(_ada, CancellationToken.None))!.AnnualLeaveDays);

        foreach (var bad in new decimal[] { -1, 367, 10.3m })
        {
            input.AnnualLeaveDays = bad;
            var refused = await new EmployeeService(_database.CreateContext(TestDatabase.TenantA)).UpdateAsync(_ada, input, CancellationToken.None);
            Assert.Contains(nameof(EmployeeInput.AnnualLeaveDays), refused.Errors.Keys);
        }

        input.AnnualLeaveDays = null;
        Assert.True((await new EmployeeService(_database.CreateContext(TestDatabase.TenantA)).UpdateAsync(_ada, input, CancellationToken.None)).Succeeded);
        Assert.Null((await new EmployeeService(_database.CreateContext(TestDatabase.TenantA)).GetAsync(_ada, CancellationToken.None))!.AnnualLeaveDays);
    }

    private static EmployeeLeave Leave(int employeeId, string type, DateTime start, DateTime end, (string From, string To)? part = null) => new()
    {
        EmployeeId = employeeId,
        LeaveType = Enum.Parse<LeaveType>(type),
        StartDate = start,
        EndDate = end,
        IsPartDay = part is not null,
        StartTime = part?.From ?? string.Empty,
        EndTime = part?.To ?? string.Empty,
    };

    private LeaveBalanceService Service() => new(_database.CreateContext(TestDatabase.TenantA));

    private void Add(object entity)
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        db.Add(entity);
        db.SaveChanges();
    }
}
