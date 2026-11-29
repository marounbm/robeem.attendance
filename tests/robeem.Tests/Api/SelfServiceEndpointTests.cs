using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using robeem.Api.Security;
using robeem.Application.Common;
using robeem.Application.HR.Holidays;
using robeem.Application.HR.Leaves;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Holidays;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Tests.Api;

/// <summary>
/// <c>api/me</c>: an employee reads their own leaves and balance and the company's holidays, and nobody else's. Run against the real controllers and
/// their [Authorize] attributes, with the application services faked.
/// </summary>
public sealed class SelfServiceEndpointTests : IAsyncLifetime
{
    private readonly FakeLeaves _leaves = new();
    private readonly FakeBalances _balances = new();
    private readonly FakeHolidays _holidays = new();
    private readonly FakeRequests _requests = new();
    private TestApi _api = null!;

    public Task InitializeAsync()
    {
        _api = TestApi.Start(services =>
        {
            services.AddSingleton<ILeaveService>(_leaves);
            services.AddSingleton<ILeaveBalanceService>(_balances);
            services.AddSingleton<ILeaveRequestService>(_requests);
            services.AddSingleton<IHolidayService>(_holidays);
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task TheLeaves_AreAlwaysTheSignedInEmployees_WhateverIsAsked()
    {
        var response = await _api.Send(HttpMethod.Get, "api/me/leaves?employeeId=99&search=someone&from=2026-01-01&to=2026-12-31&type=Annual&page=2&pageSize=50", TestApi.As(7, AttendanceRoles.Employee));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var asked = Assert.Single(_leaves.Asked);
        Assert.Equal((7, null, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), "Annual", 2, 50), (asked.EmployeeId, asked.Search, asked.From, asked.To, asked.LeaveType, asked.Page, asked.PageSize));
    }

    [Fact]
    public async Task TheBalance_IsTheSignedInEmployees_ForTheYearAsked_OrTheCurrentOne()
    {
        await _api.Send(HttpMethod.Get, "api/me/leave-balance?year=2025", TestApi.As(7, AttendanceRoles.Employee));
        await _api.Send(HttpMethod.Get, "api/me/leave-balance", TestApi.As(7, AttendanceRoles.Employee));

        Assert.Equal([(7, 2025), (7, DateTime.Today.Year)], _balances.Asked);
        var body = await (await _api.Send(HttpMethod.Get, "api/me/leave-balance", TestApi.As(7, AttendanceRoles.Employee))).Content.ReadFromJsonAsync<LeaveBalanceItem>();
        Assert.Equal(7, body!.EmployeeId);
    }

    [Fact]
    public async Task TheHolidays_AndTheirYears_AreReadable()
    {
        var holidays = await _api.Send(HttpMethod.Get, "api/me/holidays?year=2026", TestApi.As(7, AttendanceRoles.Employee));
        var years = await _api.Send(HttpMethod.Get, "api/me/holidays/years", TestApi.As(7, AttendanceRoles.Employee));

        Assert.Equal(["Labour Day"], (await holidays.Content.ReadFromJsonAsync<List<HolidayItem>>())!.Select(h => h.Name));
        Assert.Equal([2026, 2025], await years.Content.ReadFromJsonAsync<List<int>>());
        Assert.Equal([2026], _holidays.Years);
    }

    [Theory]
    [InlineData("api/me/leaves")]
    [InlineData("api/me/leave-balance")]
    [InlineData("api/me/holidays")]
    [InlineData("api/me/holidays/years")]
    public async Task OnlyTheEmployeeRole_ReadsIt(string url)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, url, TestApi.As(7, AttendanceRoles.Manager))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, url, TestApi.As(7, AttendanceRoles.HRAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.Send(HttpMethod.Get, url, null)).StatusCode);
    }

    [Theory]
    [InlineData("api/me/leaves")]
    [InlineData("api/me/leave-balance")]
    public async Task AnEmployeeLinkedToNoRecord_HasNothingToShow(string url)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, url, TestApi.As(null, AttendanceRoles.Employee))).StatusCode);
        Assert.Empty(_leaves.Asked);
        Assert.Empty(_balances.Asked);
    }

    [Fact]
    public async Task TheBalancesOfEveryone_AreForHrOnly()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leaves/balances", TestApi.As(7, AttendanceRoles.Employee))).StatusCode);

        var response = await _api.Send(HttpMethod.Get, "api/leaves/balances?year=2025&search=ada&includeInactive=true&page=3&pageSize=10", TestApi.As(null, AttendanceRoles.HRAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new LeaveBalanceFilter(2025, "ada", true, 3, 10), Assert.Single(_balances.Listed));
    }

    [Fact]
    public async Task TheTeamsBalancesAndLeaves_AreAManagersDirectReports_AndEveryoneForHr()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leave-requests/team-balances", TestApi.As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leave-requests/team-leaves", TestApi.As(null, AttendanceRoles.Manager))).StatusCode);

        await _api.Send(HttpMethod.Get, "api/leave-requests/team-balances?year=2025&search=ada&employeeId=5&includeInactive=true&page=2&pageSize=10", TestApi.As(12, AttendanceRoles.Manager));
        await _api.Send(HttpMethod.Get, "api/leave-requests/team-balances", TestApi.As(null, AttendanceRoles.HRAdministrator));
        await _api.Send(HttpMethod.Get, "api/leave-requests/team-leaves?employeeId=5&year=2025&page=3&pageSize=50", TestApi.As(12, AttendanceRoles.Manager));
        await _api.Send(HttpMethod.Get, "api/leave-requests/team-leaves", TestApi.As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator));

        var year = DateTime.Today.Year;
        Assert.Equal([new LeaveBalanceFilter(2025, "ada", true, 2, 10, 12, 5), new LeaveBalanceFilter(year, null, false, 1, 0, null, null)], _balances.Listed);
        Assert.Equal(
            [new LeaveFilter(5, null, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31), null, 3, 50, 12), new LeaveFilter(null, null, new DateTime(year, 1, 1), new DateTime(year, 12, 31), null, 1, 0, null)],
            _leaves.Asked);
    }

    [Fact]
    public async Task ARequest_IsAlwaysForTheSignedInEmployee_WhateverTheBodySays_AndARefusalIsA400()
    {
        var created = await _api.Send(HttpMethod.Post, "api/me/leave-requests", TestApi.As(7, AttendanceRoles.Employee), new { employeeId = 99, leaveType = "Sick", startDate = "2026-04-20", endDate = "2026-04-20" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal((7, "Sick"), _requests.Requested.Single());

        _requests.Refusal = "This overlaps another leave of the same employee.";
        var refused = await _api.Send(HttpMethod.Post, "api/me/leave-requests", TestApi.As(7, AttendanceRoles.Employee), new { leaveType = "Sick", startDate = "2026-04-20", endDate = "2026-04-20" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/me/leave-requests", TestApi.As(null, AttendanceRoles.Employee), new { leaveType = "Sick" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/me/leave-requests", TestApi.As(7, AttendanceRoles.Manager), new { leaveType = "Sick" })).StatusCode);
    }

    [Fact]
    public async Task TheEmployeesOwnRequests_AreListedForThemOnly()
    {
        await _api.Send(HttpMethod.Get, "api/me/leave-requests?page=2&pageSize=10", TestApi.As(7, AttendanceRoles.Employee));

        Assert.Equal([(7, 2, 10)], _requests.Mine);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/me/leave-requests", TestApi.As(null, AttendanceRoles.Employee))).StatusCode);
    }

    [Fact]
    public async Task TheApprovers_AreManagersAndHr_AndAManagerNeedsAnEmployeeWhileHrDoesNot()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leave-requests/pending", TestApi.As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leave-requests/pending", TestApi.As(null, AttendanceRoles.Manager))).StatusCode);

        await _api.Send(HttpMethod.Get, "api/leave-requests/pending?page=3&pageSize=50", TestApi.As(12, AttendanceRoles.Manager));
        await _api.Send(HttpMethod.Get, "api/leave-requests/pending", TestApi.As(null, AttendanceRoles.HRAdministrator));
        await _api.Send(HttpMethod.Get, "api/leave-requests/pending", TestApi.As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator));

        Assert.Equal([(new LeaveApprover(12, true, false), 3, 50), (new LeaveApprover(0, false, true), 1, 0), (new LeaveApprover(14, true, true), 1, 0)], _requests.PendingAsked);
    }

    [Fact]
    public async Task ADecision_IsMadeByTheUser_NeverBySomeoneTheBodyNames_AndItsRefusalsAreAnswered()
    {
        var approved = await _api.Send(HttpMethod.Post, "api/leave-requests/5/decision", TestApi.As(12, AttendanceRoles.Manager), new { approved = true, note = "Enjoy" });
        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        Assert.Equal((5, new LeaveApprover(12, true, false), true, "Enjoy"), _requests.Decisions.Single());

        _requests.Refusal = "Only the employee's manager, or HR, can decide this request.";
        Assert.Equal(HttpStatusCode.BadRequest, (await _api.Send(HttpMethod.Post, "api/leave-requests/5/decision", TestApi.As(12, AttendanceRoles.Manager), new { approved = true })).StatusCode);

        _requests.Refusal = null;
        _requests.Missing = true;
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Send(HttpMethod.Post, "api/leave-requests/9/decision", TestApi.As(null, AttendanceRoles.HRAdministrator), new { approved = false, note = "No" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/leave-requests/5/decision", TestApi.As(7, AttendanceRoles.Employee), new { approved = true })).StatusCode);
    }

    [Fact]
    public async Task ApplyingOnBehalf_IsForManagersAndHr_AsTheUser_AndTheEmployeeIsInTheBody()
    {
        var created = await _api.Send(HttpMethod.Post, "api/leave-requests", TestApi.As(12, AttendanceRoles.Manager), new { employeeId = 5, leaveType = "Annual", startDate = "2026-04-20", endDate = "2026-04-20" });
        var hr = await _api.Send(HttpMethod.Post, "api/leave-requests", TestApi.As(null, AttendanceRoles.HRAdministrator), new { employeeId = 6, leaveType = "Annual", startDate = "2026-04-20", endDate = "2026-04-20" });

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (created.StatusCode, hr.StatusCode));
        Assert.Equal([(new LeaveApprover(12, true, false), 5), (new LeaveApprover(0, false, true), 6)], _requests.OnBehalf);

        _requests.Refusal = "You can apply for a leave only for your direct reports.";
        Assert.Equal(HttpStatusCode.BadRequest, (await _api.Send(HttpMethod.Post, "api/leave-requests", TestApi.As(12, AttendanceRoles.Manager), new { employeeId = 9 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/leave-requests", TestApi.As(7, AttendanceRoles.Employee), new { employeeId = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Post, "api/leave-requests", TestApi.As(null, AttendanceRoles.Manager), new { employeeId = 5 })).StatusCode);
    }

    [Fact]
    public async Task TheApplicants_AreOfferedToApproversOnly_AndOneThatMayNotBeAppliedForIsA404()
    {
        var found = await _api.Send(HttpMethod.Get, "api/leave-requests/employees?search=ed", TestApi.As(12, AttendanceRoles.Manager));
        Assert.Equal("Ed Norton", (await found.Content.ReadFromJsonAsync<List<EmployeeLookupItem>>())!.Single().Name);
        Assert.Equal(HttpStatusCode.OK, (await _api.Send(HttpMethod.Get, "api/leave-requests/employees/5", TestApi.As(12, AttendanceRoles.Manager))).StatusCode);

        _requests.Missing = true;
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Send(HttpMethod.Get, "api/leave-requests/employees/5", TestApi.As(12, AttendanceRoles.Manager))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Send(HttpMethod.Get, "api/leave-requests/employees", TestApi.As(7, AttendanceRoles.Employee))).StatusCode);
    }

    private sealed class FakeRequests : ILeaveRequestService
    {
        public List<(int EmployeeId, string LeaveType)> Requested { get; } = [];

        public List<(LeaveApprover Applicant, int EmployeeId)> OnBehalf { get; } = [];

        public List<(int EmployeeId, int Page, int PageSize)> Mine { get; } = [];

        public List<(LeaveApprover Approver, int Page, int PageSize)> PendingAsked { get; } = [];

        public List<(int Id, LeaveApprover Approver, bool Approved, string? Note)> Decisions { get; } = [];

        public string? Refusal { get; set; }

        public bool Missing { get; set; }

        public Task<SaveResult> RequestAsync(int employeeId, LeaveInput input, CancellationToken cancellationToken)
        {
            Requested.Add((employeeId, input.LeaveType));
            return Task.FromResult(Refusal is null ? SaveResult.Success(1) : SaveResult.Invalid(nameof(LeaveInput.StartDate), Refusal));
        }

        public Task<SaveResult> RequestOnBehalfAsync(LeaveApprover applicant, int employeeId, LeaveInput input, CancellationToken cancellationToken)
        {
            OnBehalf.Add((applicant, employeeId));
            return Task.FromResult(Refusal is null ? SaveResult.Success(3) : SaveResult.Invalid(nameof(LeaveInput.EmployeeId), Refusal));
        }

        public Task<IReadOnlyList<EmployeeLookupItem>> ListApplicantsAsync(LeaveApprover applicant, string? search, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EmployeeLookupItem>>([new EmployeeLookupItem { Id = 5, EmployeeNumber = "E-5", Name = "Ed Norton" }]);

        public Task<EmployeeLookupItem?> GetApplicantAsync(LeaveApprover applicant, int employeeId, CancellationToken cancellationToken) =>
            Task.FromResult(Missing ? null : new EmployeeLookupItem { Id = employeeId, EmployeeNumber = "E-5", Name = "Ed Norton" });

        public Task<PagedResult<LeaveRequestItem>> ListMineAsync(int employeeId, int page, int pageSize, CancellationToken cancellationToken)
        {
            Mine.Add((employeeId, page, pageSize));
            return Task.FromResult(new PagedResult<LeaveRequestItem> { Items = [], Total = 0, Page = 1, PageSize = 20 });
        }

        public Task<PagedResult<LeaveRequestItem>> ListPendingAsync(LeaveApprover approver, int page, int pageSize, CancellationToken cancellationToken)
        {
            PendingAsked.Add((approver, page, pageSize));
            return Task.FromResult(new PagedResult<LeaveRequestItem> { Items = [], Total = 0, Page = 1, PageSize = 20 });
        }

        public Task<SaveResult> DecideAsync(int requestId, LeaveApprover approver, LeaveRequestDecision decision, CancellationToken cancellationToken)
        {
            Decisions.Add((requestId, approver, decision.Approved, decision.Note));
            return Task.FromResult(Missing ? SaveResult.Missing() : Refusal is null ? SaveResult.Success(requestId) : SaveResult.Invalid(nameof(LeaveRequestDecision.Approved), Refusal));
        }
    }

    private sealed class FakeLeaves : ILeaveService
    {
        public List<LeaveFilter> Asked { get; } = [];

        public Task<PagedResult<LeaveListItem>> ListAsync(LeaveFilter filter, CancellationToken cancellationToken)
        {
            Asked.Add(filter);
            return Task.FromResult(new PagedResult<LeaveListItem> { Items = [], Total = 0, Page = 1, PageSize = 20 });
        }

        public Task<LeaveListItem?> GetAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(IReadOnlyDictionary<string, string> Errors, EmployeeLeave Leave)> PrepareAsync(LeaveInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> CreateAsync(LeaveInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> UpdateAsync(int id, LeaveInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> DeleteAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeBalances : ILeaveBalanceService
    {
        public List<(int EmployeeId, int Year)> Asked { get; } = [];

        public List<LeaveBalanceFilter> Listed { get; } = [];

        public Task<PagedResult<LeaveBalanceItem>> ListAsync(LeaveBalanceFilter filter, CancellationToken cancellationToken)
        {
            Listed.Add(filter);
            return Task.FromResult(new PagedResult<LeaveBalanceItem> { Items = [], Total = 0, Page = 1, PageSize = 20 });
        }

        public Task<LeaveBalanceItem?> GetAsync(int employeeId, int year, CancellationToken cancellationToken)
        {
            Asked.Add((employeeId, year));
            return Task.FromResult<LeaveBalanceItem?>(new LeaveBalanceItem { EmployeeId = employeeId, Year = year });
        }
    }

    private sealed class FakeHolidays : IHolidayService
    {
        public List<int> Years { get; } = [];

        public Task<IReadOnlyList<HolidayItem>> ListAsync(int year, CancellationToken cancellationToken)
        {
            Years.Add(year);
            return Task.FromResult<IReadOnlyList<HolidayItem>>([new HolidayItem { Id = 1, Date = new DateTime(year, 5, 1), Name = "Labour Day" }]);
        }

        public Task<IReadOnlyList<int>> ListYearsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<int>>([2026, 2025]);

        public Task<HolidayItem?> GetAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> CreateAsync(HolidayInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> UpdateAsync(int id, HolidayInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SaveResult> DeleteAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
