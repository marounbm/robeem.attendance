using robeem.Application.Common;
using robeem.Application.HR.Absence;
using robeem.Application.HR.Leaves;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Tests.HR;

public sealed class LeaveRequestServiceTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly int _boss;
    private readonly int _ben;
    private readonly int _cy;

    public LeaveRequestServiceTests()
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        var boss = new Profile { EmployeeNumber = "E-1", FirstName = "Ada", LastName = "Lovelace", Title = "Ada Lovelace" };
        db.Add(boss);
        db.SaveChanges();
        var ben = new Profile { EmployeeNumber = "E-2", FirstName = "Ben", LastName = "Franklin", Title = "Ben Franklin", ManagerId = boss.Id };
        var cy = new Profile { EmployeeNumber = "E-3", FirstName = "Cy", LastName = "Young", Title = "Cy Young" };
        db.AddRange(ben, cy);
        db.SaveChanges();
        (_boss, _ben, _cy) = (boss.Id, ben.Id, cy.Id);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task ARequest_IsPending_ForTheEmployeeWhoAsked_WhateverTheInputSays()
    {
        var result = await RequestAsync(_ben, Input(_cy, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21), "Sick", notes: " Flu "));

        Assert.True(result.Succeeded);
        var mine = (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single();
        Assert.Equal((_ben, "Sick", "Pending", "Flu"), (mine.EmployeeId, mine.LeaveType, mine.Status, mine.Notes));
        Assert.Equal((new DateTime(2026, 4, 20), new DateTime(2026, 4, 21)), (mine.StartDate, mine.EndDate));
        Assert.Empty((await Service().ListMineAsync(_cy, 1, 20, CancellationToken.None)).Items);
        Assert.Empty(Leaves());
    }

    [Fact]
    public async Task ARequest_IsHeldToTheRulesOfALeave()
    {
        Assert.Contains(nameof(LeaveInput.EndDate), (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 5), new DateTime(2026, 4, 4)))).Errors.Keys);
        Assert.Contains(nameof(LeaveInput.LeaveType), (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 5), new DateTime(2026, 4, 5), "Holiday"))).Errors.Keys);
        Assert.Contains(nameof(LeaveInput.StartTime), (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 5), new DateTime(2026, 4, 5), part: ("25:00", "12:00")))).Errors.Keys);

        // A part of a day is saved with its times normalized, as a leave is.
        Assert.True((await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 6), new DateTime(2026, 4, 6), part: ("9:30", "12:00")))).Succeeded);
        Assert.Equal(("09:30", "12:00"), ((await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single().StartTime, (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single().EndTime));
    }

    [Fact]
    public async Task ARequest_MayNotOverlapALeaveOrAnotherRequestStillPending_ButAnotherEmployeeMay()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = _ben, LeaveType = LeaveType.Annual, StartDate = new DateTime(2026, 4, 6), EndDate = new DateTime(2026, 4, 8) });
            db.SaveChanges();
        }

        Assert.Contains(nameof(LeaveInput.StartDate), (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 8), new DateTime(2026, 4, 9)))).Errors.Keys);

        Assert.True((await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 22)))).Succeeded);
        Assert.Contains(nameof(LeaveInput.StartDate), (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 22), new DateTime(2026, 4, 23)))).Errors.Keys);
        Assert.True((await RequestAsync(_cy, Input(_cy, new DateTime(2026, 4, 20), new DateTime(2026, 4, 22)))).Succeeded);
        Assert.True((await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 23), new DateTime(2026, 4, 23)))).Succeeded);
    }

    [Fact]
    public async Task ApprovingARequest_AddsTheLeave_AndRecordsWhoDecidedAndWhen()
    {
        var id = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21), "Annual", notes: "Trip"))).Id!.Value;

        var result = await DecideAsync(id, new LeaveApprover(_boss, true, false), approved: true, note: "Enjoy");

        Assert.True(result.Succeeded);
        var leave = Assert.Single(Leaves());
        Assert.Equal((_ben, LeaveType.Annual, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21), "Trip"), (leave.EmployeeId, leave.LeaveType, leave.StartDate, leave.EndDate, leave.Notes));
        var request = (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single();
        Assert.Equal(("Approved", "Ada Lovelace", "Enjoy"), (request.Status, request.DecidedByName, request.DecisionNote));
        Assert.NotNull(request.DecidedOn);
        using var db = _database.CreateContext(TestDatabase.TenantA);
        Assert.Equal((leave.Id, _boss), (db.LeaveRequests.Single().LeaveId, db.LeaveRequests.Single().DecidedById));
    }

    [Fact]
    public async Task ARejection_NeedsANote_AddsNoLeave_AndIsFinal()
    {
        var id = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21)))).Id!.Value;
        var hr = new LeaveApprover(0, false, true);

        Assert.Contains(nameof(LeaveRequestDecision.Note), (await DecideAsync(id, hr, approved: false, note: "  ")).Errors.Keys);
        Assert.True((await DecideAsync(id, hr, approved: false, note: "Peak season")).Succeeded);

        Assert.Empty(Leaves());
        var request = (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single();
        Assert.Equal(("Rejected", "HR", "Peak season"), (request.Status, request.DecidedByName, request.DecisionNote));
        Assert.Contains(nameof(LeaveRequestDecision.Approved), (await DecideAsync(id, hr, approved: true, note: null)).Errors.Keys);
        Assert.Empty(Leaves());
    }

    [Fact]
    public async Task OnlyTheEmployeesManager_OrHr_DecidesARequest_AndNobodyTheirOwn()
    {
        var bens = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 20)))).Id!.Value;
        var cys = (await RequestAsync(_cy, Input(_cy, new DateTime(2026, 4, 20), new DateTime(2026, 4, 20)))).Id!.Value;

        // Cy has no manager, so a manager of someone else may not decide; Ben cannot decide his own, even as HR.
        Assert.Contains(nameof(LeaveRequestDecision.Approved), (await DecideAsync(cys, new LeaveApprover(_boss, true, false), true, null)).Errors.Keys);
        Assert.Contains(nameof(LeaveRequestDecision.Approved), (await DecideAsync(bens, new LeaveApprover(_ben, true, true), true, null)).Errors.Keys);
        Assert.Contains(nameof(LeaveRequestDecision.Approved), (await DecideAsync(bens, new LeaveApprover(_cy, false, false), true, null)).Errors.Keys);
        Assert.Empty(Leaves());

        Assert.True((await DecideAsync(bens, new LeaveApprover(_boss, true, false), true, null)).Succeeded);
        Assert.True((await DecideAsync(cys, new LeaveApprover(_boss, true, true), true, null)).Succeeded);
        Assert.True((await DecideAsync(99999, new LeaveApprover(_boss, true, true), true, null)).NotFound);
    }

    [Fact]
    public async Task ApprovalIsRefused_AndTheRequestStaysPending_WhenALeaveNowOverlaps()
    {
        var id = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 22)))).Id!.Value;
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = _ben, LeaveType = LeaveType.Sick, StartDate = new DateTime(2026, 4, 21), EndDate = new DateTime(2026, 4, 21) });
            db.SaveChanges();
        }

        var refused = await DecideAsync(id, new LeaveApprover(_boss, true, false), true, null);

        Assert.Contains("overlaps", refused.Errors[nameof(LeaveRequestDecision.Approved)]);
        Assert.Equal("Pending", (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Single().Status);
        Assert.Single(Leaves());
        Assert.True((await DecideAsync(id, new LeaveApprover(_boss, true, false), false, "Overlaps your sick leave")).Succeeded);
    }

    [Fact]
    public async Task ThePendingQueue_IsEachApproversOwn_OldestFirst_AndPaged()
    {
        var first = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 1), new DateTime(2026, 4, 1)))).Id!.Value;
        var second = (await RequestAsync(_cy, Input(_cy, new DateTime(2026, 4, 2), new DateTime(2026, 4, 2)))).Id!.Value;
        var third = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 3), new DateTime(2026, 4, 3)))).Id!.Value;
        var bossAsHr = (await RequestAsync(_boss, Input(_boss, new DateTime(2026, 4, 4), new DateTime(2026, 4, 4)))).Id!.Value;

        var manager = await Service().ListPendingAsync(new LeaveApprover(_boss, true, false), 1, 20, CancellationToken.None);
        var hr = await Service().ListPendingAsync(new LeaveApprover(0, false, true), 1, 20, CancellationToken.None);
        var both = await Service().ListPendingAsync(new LeaveApprover(_boss, true, true), 1, 20, CancellationToken.None);
        var nobody = await Service().ListPendingAsync(new LeaveApprover(_cy, false, false), 1, 20, CancellationToken.None);

        Assert.Equal([first, third], manager.Items.Select(i => i.Id));
        Assert.Equal([first, second, third, bossAsHr], hr.Items.Select(i => i.Id));
        Assert.Equal([first, second, third], both.Items.Select(i => i.Id));
        Assert.Empty(nobody.Items);

        // The pages together are the whole queue once, in order; a page past the end is the last page; the size is clamped.
        var pages = new List<int>();
        for (var page = 1; page <= 2; page++)
        {
            pages.AddRange((await Service().ListPendingAsync(new LeaveApprover(0, false, true), page, 2, CancellationToken.None)).Items.Select(i => i.Id));
        }

        var past = await Service().ListPendingAsync(new LeaveApprover(0, false, true), 9, 2, CancellationToken.None);
        Assert.Equal([first, second, third, bossAsHr], pages);
        Assert.Equal((2, 4), (past.Page, past.Total));
        Assert.Equal([third, bossAsHr], past.Items.Select(i => i.Id));
        Assert.Equal(200, (await Service().ListPendingAsync(new LeaveApprover(0, false, true), 1, 9999, CancellationToken.None)).PageSize);

        await DecideAsync(first, new LeaveApprover(_boss, true, false), false, "No");
        Assert.Equal([third], (await Service().ListPendingAsync(new LeaveApprover(_boss, true, false), 1, 20, CancellationToken.None)).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task AManagerAppliesForADirectReport_AndTheLeaveIsAddedAtOnce_WithTheRequestKeptOnRecord()
    {
        var result = await Service().RequestOnBehalfAsync(new LeaveApprover(_boss, true, false), _ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21), "Annual", notes: "Family"), CancellationToken.None);

        Assert.True(result.Succeeded);
        var leave = Assert.Single(Leaves());
        Assert.Equal((_ben, LeaveType.Annual, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21), "Family"), (leave.EmployeeId, leave.LeaveType, leave.StartDate, leave.EndDate, leave.Notes));
        var request = Assert.Single((await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items);
        Assert.Equal(("Approved", "Ada Lovelace", "Ada Lovelace"), (request.Status, request.RequestedByName, request.DecidedByName));
        Assert.Empty((await Service().ListPendingAsync(new LeaveApprover(0, false, true), 1, 20, CancellationToken.None)).Items);
    }

    [Fact]
    public async Task OnBehalf_AManagerMayNotApplyForAnyoneButTheirReports_NorForThemselves_ButHrMayForAnyone()
    {
        var input = Input(_cy, new DateTime(2026, 4, 20), new DateTime(2026, 4, 20));

        // Cy has no manager; Ben's manager is the boss. Neither Ben nor the boss can apply for themselves.
        Assert.Contains(nameof(LeaveInput.EmployeeId), (await Service().RequestOnBehalfAsync(new LeaveApprover(_boss, true, false), _cy, input, CancellationToken.None)).Errors.Keys);
        Assert.Contains(nameof(LeaveInput.EmployeeId), (await Service().RequestOnBehalfAsync(new LeaveApprover(_boss, true, true), _boss, Input(_boss, new DateTime(2026, 4, 20), new DateTime(2026, 4, 20)), CancellationToken.None)).Errors.Keys);
        Assert.Contains(nameof(LeaveInput.EmployeeId), (await Service().RequestOnBehalfAsync(new LeaveApprover(_ben, false, false), _cy, input, CancellationToken.None)).Errors.Keys);
        Assert.Contains(nameof(LeaveInput.EmployeeId), (await Service().RequestOnBehalfAsync(new LeaveApprover(_boss, true, false), 99999, input, CancellationToken.None)).Errors.Keys);
        Assert.Empty(Leaves());

        var hr = await Service().RequestOnBehalfAsync(new LeaveApprover(0, false, true), _cy, input, CancellationToken.None);
        Assert.True(hr.Succeeded);
        Assert.Equal("HR", Assert.Single((await Service().ListMineAsync(_cy, 1, 20, CancellationToken.None)).Items).RequestedByName);
    }

    [Fact]
    public async Task OnBehalf_ALeaveThatIsNotValid_OrOverlapsARequestStillPending_AddsNothingAndLeavesNoRequest()
    {
        var manager = new LeaveApprover(_boss, true, false);
        Assert.Contains(nameof(LeaveInput.EndDate), (await Service().RequestOnBehalfAsync(manager, _ben, Input(_ben, new DateTime(2026, 4, 5), new DateTime(2026, 4, 4)), CancellationToken.None)).Errors.Keys);

        // Ben's own request is waiting: the manager decides it rather than adding another over it.
        await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 22)));
        Assert.Contains(nameof(LeaveInput.StartDate), (await Service().RequestOnBehalfAsync(manager, _ben, Input(_ben, new DateTime(2026, 4, 21), new DateTime(2026, 4, 21)), CancellationToken.None)).Errors.Keys);

        Assert.Empty(Leaves());
        Assert.Equal(["Pending"], (await Service().ListMineAsync(_ben, 1, 20, CancellationToken.None)).Items.Select(i => i.Status));
    }

    [Fact]
    public async Task OnBehalf_NoInactiveEmployeeIsAppliedFor()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.Profiles.Single(p => p.Id == _ben).IsActive = false;
            db.SaveChanges();
        }

        var refused = await Service().RequestOnBehalfAsync(new LeaveApprover(_boss, true, true), _ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 20)), CancellationToken.None);

        Assert.Contains(nameof(LeaveInput.EmployeeId), refused.Errors.Keys);
    }

    [Fact]
    public async Task TheApplicants_AreAManagersReports_OrWhomHrSearchesFor_NeverTheUserNorTheInactive()
    {
        using (var db = _database.CreateContext(TestDatabase.TenantA))
        {
            db.Add(new Profile { EmployeeNumber = "E-4", FirstName = "Di", LastName = "Prince", Title = "Di Prince", ManagerId = _boss, IsActive = false });
            db.Add(new Profile { EmployeeNumber = "E-5", FirstName = "Ed", LastName = "Norton", Title = "Ed Norton", ManagerId = _boss });
            db.SaveChanges();
        }

        var manager = new LeaveApprover(_boss, true, false);
        var hr = new LeaveApprover(_boss, false, true);

        Assert.Equal(["E-2", "E-5"], (await Service().ListApplicantsAsync(manager, null, CancellationToken.None)).Select(e => e.EmployeeNumber));
        Assert.Equal(["E-2"], (await Service().ListApplicantsAsync(manager, " FRANK ", CancellationToken.None)).Select(e => e.EmployeeNumber));
        Assert.Empty(await Service().ListApplicantsAsync(hr, null, CancellationToken.None));
        Assert.Equal(["E-3"], (await Service().ListApplicantsAsync(hr, "young", CancellationToken.None)).Select(e => e.EmployeeNumber));
        Assert.DoesNotContain(await Service().ListApplicantsAsync(hr, "e-", CancellationToken.None), e => e.Id == _boss || e.EmployeeNumber == "E-4");
        Assert.Empty(await Service().ListApplicantsAsync(new LeaveApprover(_cy, false, false), "e-", CancellationToken.None));

        Assert.Equal("Ben Franklin", (await Service().GetApplicantAsync(manager, _ben, CancellationToken.None))!.Name);
        Assert.Null(await Service().GetApplicantAsync(manager, _cy, CancellationToken.None));
        Assert.Null(await Service().GetApplicantAsync(manager, _boss, CancellationToken.None));
        Assert.NotNull(await Service().GetApplicantAsync(hr, _cy, CancellationToken.None));
    }

    [Fact]
    public async Task AnApprovedLeave_TellsWhoeverWorksFromAbsences()
    {
        var notifier = new RecordingNotifier();
        var id = (await RequestAsync(_ben, Input(_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21)))).Id!.Value;
        var db = _database.CreateContext(TestDatabase.TenantA);
        var leaves = new LeaveService(db, notifier);

        await new LeaveRequestService(db, leaves).DecideAsync(id, new LeaveApprover(_boss, true, false), new LeaveRequestDecision { Approved = true }, CancellationToken.None);

        Assert.Equal([((int?)_ben, new DateTime(2026, 4, 20), new DateTime(2026, 4, 21))], notifier.Changes);
    }

    private static LeaveInput Input(int employeeId, DateTime start, DateTime end, string type = "Annual", (string? From, string? To)? part = null, string? notes = null) => new()
    {
        EmployeeId = employeeId,
        LeaveType = type,
        StartDate = start,
        EndDate = end,
        IsPartDay = part is not null,
        StartTime = part?.From,
        EndTime = part?.To,
        Notes = notes,
    };

    private LeaveRequestService Service()
    {
        var db = _database.CreateContext(TestDatabase.TenantA);
        return new LeaveRequestService(db, new LeaveService(db));
    }

    private Task<SaveResult> RequestAsync(int employeeId, LeaveInput input) => Service().RequestAsync(employeeId, input, CancellationToken.None);

    private Task<SaveResult> DecideAsync(int id, LeaveApprover approver, bool approved, string? note) =>
        Service().DecideAsync(id, approver, new LeaveRequestDecision { Approved = approved, Note = note }, CancellationToken.None);

    private List<EmployeeLeave> Leaves()
    {
        using var db = _database.CreateContext(TestDatabase.TenantA);
        return db.EmployeeLeaves.OrderBy(l => l.Id).ToList();
    }

    private sealed class RecordingNotifier : IAbsenceChangeNotifier
    {
        public List<(int? EmployeeId, DateTime From, DateTime To)> Changes { get; } = [];

        public Task AbsenceChangedAsync(int? employeeId, DateTime from, DateTime to, CancellationToken cancellationToken)
        {
            Changes.Add((employeeId, from, to));
            return Task.CompletedTask;
        }
    }
}
