using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Holidays;
using robeem.Contracts.HR.Leaves;
using robeem.Web.ApiClients;
using robeem.Web.Controllers;
using robeem.Web.Models;

namespace robeem.Tests.Web;

public sealed class LeavesWebTests
{
    [Fact]
    public void ThePager_KeepsEveryFilterAndThePageSize_OnEveryPageLink()
    {
        var model = new LeavesIndexViewModel
        {
            EmployeeId = 7,
            Search = "ada",
            From = new DateTime(2026, 1, 1),
            To = new DateTime(2026, 12, 31),
            LeaveType = "Sick",
            Page = 1,
            PageSize = 50,
            Total = 130,
        };

        var link = model.Pager.For(3);

        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["pageSize"] = "50",
                ["employeeId"] = "7",
                ["search"] = "ada",
                ["from"] = "2026-01-01",
                ["to"] = "2026-12-31",
                ["type"] = "Sick",
                ["page"] = "3",
            },
            link);
        Assert.Equal(3, model.Pager.PageCount);
    }

    [Fact]
    public void ThePager_OmitsFiltersThatAreNotSet()
    {
        var link = new LeavesIndexViewModel { Page = 1, PageSize = 20, Total = 100 }.Pager.For(2);

        Assert.Equal(new Dictionary<string, string?> { ["pageSize"] = "20", ["page"] = "2" }, link);
    }

    [Fact]
    public async Task TheLeavesClient_SendsEveryFilter_AndAnEmptySearchIsLeftOut()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":20}""");
        var client = new LeavesApiClient(handler.CreateClient());

        await client.ListAsync(7, "ada", new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), "Sick", 2, 50, CancellationToken.None);
        await client.ListAsync(null, " ", null, null, null, 1, 20, CancellationToken.None);

        Assert.Equal("/api/leaves?page=2&pageSize=50&employeeId=7&search=ada&from=2026-01-01&to=2026-06-30&type=Sick", handler.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal("/api/leaves?page=1&pageSize=20", handler.Requests[1].RequestUri!.PathAndQuery);
    }

    [Fact]
    public void TheBalancesPager_KeepsTheYearAndEveryFilter_AndChangingTheYearKeepsThemToo()
    {
        var model = new LeaveBalancesViewModel { Year = 2026, Search = "ada", IncludeInactive = true, Page = 1, PageSize = 50, Total = 130 };

        Assert.Equal(
            new Dictionary<string, string?> { ["year"] = "2026", ["pageSize"] = "50", ["search"] = "ada", ["includeInactive"] = "true", ["page"] = "3" },
            model.Pager.For(3));
        Assert.Equal("2025", model.ForYear(2025)["year"]);
        Assert.Equal("ada", model.ForYear(2025)["search"]);
        Assert.False(new LeaveBalancesViewModel { Year = 2026 }.Pager.For(2).ContainsKey("includeInactive"));
    }

    [Fact]
    public async Task TheLeavesLandingPage_ShowsTheBalancesOfTheWorkingYear_AndOnlyAPageSizeTheScreenOffers()
    {
        var leaves = new FakeLeavesClient();
        var controller = new LeavesController(leaves, null!);

        var model = (LeaveBalancesViewModel)((ViewResult)await controller.Index(2025, "ada", true, 0, 37, CancellationToken.None)).Model!;
        await controller.Index(null, null, false, 2, 100, CancellationToken.None);

        Assert.Equal([(2025, "ada", true, 1, 20), (DateTime.Today.Year, null, false, 2, 100)], leaves.BalancesAsked);
        Assert.Equal((2025, "ada", true, 20), (model.Year, model.Search, model.IncludeInactive, model.PageSize));
        Assert.Equal("E-1", Assert.Single(model.Balances).EmployeeNumber);
    }

    [Fact]
    public async Task AfterASave_TheLeavesListIsShown_NotTheBalances()
    {
        var controller = new LeavesController(new FakeLeavesClient(), null!);

        controller.TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData());
        var result = Assert.IsType<RedirectToActionResult>(await controller.Remove(4, 7, CancellationToken.None));

        Assert.Equal(("All", 7), (result.ActionName, result.RouteValues!["employeeId"]));
    }

    [Fact]
    public async Task TheBalancesClient_SendsTheYearAndTheFilters()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":20}""");
        var client = new LeavesApiClient(handler.CreateClient());

        await client.ListBalancesAsync(2026, "ada", true, 2, 50, CancellationToken.None);
        await client.ListBalancesAsync(2025, " ", false, 1, 20, CancellationToken.None);

        Assert.Equal("/api/leaves/balances?year=2026&page=2&pageSize=50&search=ada&includeInactive=true", handler.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal("/api/leaves/balances?year=2025&page=1&pageSize=20", handler.Requests[1].RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task TheMyClient_AsksTheApiForTheEmployeesOwnLeavesBalanceAndTheHolidays()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":20}""");
        var client = new MyApiClient(handler.CreateClient());

        await client.ListLeavesAsync(new DateTime(2026, 1, 1), null, "Sick", 2, 10, CancellationToken.None);
        var balance = new MyApiClient(new StubHttpHandler(HttpStatusCode.OK, """{"employeeId":7,"year":2026,"allowedDays":21,"takenDays":5,"remainingDays":16,"otherLeaveDays":1}""").CreateClient());
        var read = await balance.GetLeaveBalanceAsync(2026, CancellationToken.None);
        var holidays = new StubHttpHandler(HttpStatusCode.OK, "[]");
        await new MyApiClient(holidays.CreateClient()).ListHolidaysAsync(2026, CancellationToken.None);
        await new MyApiClient(holidays.CreateClient()).ListHolidayYearsAsync(CancellationToken.None);

        Assert.Equal("/api/me/leaves?page=2&pageSize=10&from=2026-01-01&type=Sick", handler.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal((7, 21m, 5m, 16m, 1m), (read.EmployeeId, read.AllowedDays!.Value, read.TakenDays, read.RemainingDays!.Value, read.OtherLeaveDays));
        Assert.Equal(["/api/me/holidays?year=2026", "/api/me/holidays/years"], holidays.Requests.Select(r => r.RequestUri!.PathAndQuery));
    }

    [Fact]
    public async Task MyLeaves_ShowsTheBalanceOfTheYear_AndAPageSizeTheScreenOffers()
    {
        var my = new FakeMy();
        var controller = new MyLeavesController(my);

        var model = (MyLeavesViewModel)((ViewResult)await controller.Index(2025, null, null, "nonsense", 0, 37, CancellationToken.None)).Model!;

        Assert.Equal((2025, null, 20, 2025), (model.Year, model.LeaveType, model.PageSize, model.Balance!.Year));
        Assert.Equal("2025", model.Pager.For(2)["year"]);
        Assert.Equal([(null, 1, 20)], my.LeavesAsked);
    }

    [Fact]
    public void TheApplyForm_StartsOnTheDayItWasOpenedFor_OrToday()
    {
        var controller = new MyLeavesController(new FakeMy());

        var forDay = (LeaveRequestFormViewModel)((ViewResult)controller.Apply(new DateTime(2026, 4, 20, 13, 0, 0))).Model!;
        var forToday = (LeaveRequestFormViewModel)((ViewResult)controller.Apply(null)).Model!;

        Assert.Equal((new DateTime(2026, 4, 20), new DateTime(2026, 4, 20), "Annual"), (forDay.Input.StartDate, forDay.Input.EndDate, forDay.Input.LeaveType));
        Assert.Equal(DateTime.Today, forToday.Input.StartDate);
    }

    [Fact]
    public async Task ASentRequest_GoesToTheApi_AndTheEmployeeSeesTheirRequests()
    {
        var my = new FakeMy();
        var controller = new MyLeavesController(my) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData()) };
        var model = new LeaveRequestFormViewModel { Input = new LeaveInput { LeaveType = "Sick", StartDate = new DateTime(2026, 4, 20), EndDate = new DateTime(2026, 4, 21), Notes = "Flu" } };

        var result = Assert.IsType<RedirectToActionResult>(await controller.Apply(model, CancellationToken.None));

        Assert.Equal("Requests", result.ActionName);
        Assert.Equal(("Sick", "Flu"), (Assert.Single(my.Requested).LeaveType, my.Requested[0].Notes));
        Assert.Contains("waits", (string)controller.TempData["StatusMessage"]!);
    }

    [Fact]
    public async Task ARefusedRequest_ShowsTheFormAgain_WithTheReasonOnTheField()
    {
        var my = new FakeMy { RequestResult = ApiSaveResult.Invalid(new Dictionary<string, string> { [nameof(LeaveInput.StartDate)] = "This overlaps another leave of the same employee.", [string.Empty] = "Nope." }) };
        var controller = new MyLeavesController(my);

        var view = Assert.IsType<ViewResult>(await controller.Apply(new LeaveRequestFormViewModel(), CancellationToken.None));

        Assert.Contains("overlaps", controller.ModelState["Input.StartDate"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Nope.", controller.ModelState[string.Empty]!.Errors.Single().ErrorMessage);
        Assert.IsType<LeaveRequestFormViewModel>(view.Model);
    }

    [Fact]
    public async Task TheRequestsPage_IsPaged_AndOnlyOffersAPageSizeTheScreenHas()
    {
        var controller = new MyLeavesController(new FakeMy());

        var model = (MyLeaveRequestsViewModel)((ViewResult)await controller.Requests(0, 37, CancellationToken.None)).Model!;

        Assert.Equal((1, 20, 41), (model.Page, model.PageSize, model.Total));
        Assert.Equal("20", model.Pager.For(2)["pageSize"]);
    }

    [Theory]
    [InlineData(true, "approved")]
    [InlineData(false, "rejected")]
    public async Task AnApprover_DecidesARequest_AndReturnsToTheQueueAsItWas(bool approved, string word)
    {
        var requests = new FakeRequests();
        var controller = new LeaveRequestsController(requests) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData()) };

        var result = Assert.IsType<RedirectToActionResult>(await controller.Decide(7, approved, "Cover is arranged", 3, 50, CancellationToken.None));

        Assert.Equal([(7, approved, "Cover is arranged")], requests.Decided);
        Assert.Contains(word, (string)controller.TempData["StatusMessage"]!);
        Assert.Equal(("Index", 3, 50), (result.ActionName, result.RouteValues!["page"], result.RouteValues["pageSize"]));
    }

    [Fact]
    public async Task ARefusedDecision_ShowsTheApisReason_AndAMissingRequestIsA404()
    {
        var requests = new FakeRequests { Result = ApiSaveResult.Invalid(new Dictionary<string, string> { ["Note"] = "Say why the request is rejected." }) };
        var controller = new LeaveRequestsController(requests) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData()) };

        await controller.Decide(7, false, null, 1, 20, CancellationToken.None);
        Assert.Equal("Say why the request is rejected.", controller.TempData["ErrorMessage"]);

        requests.Result = ApiSaveResult.Missing();
        Assert.IsType<NotFoundResult>(await controller.Decide(7, true, null, 1, 20, CancellationToken.None));
    }

    [Fact]
    public async Task TheTeamsBalances_AreAskedForTheYear_AndEveryPageLinkKeepsTheFilters()
    {
        var requests = new FakeRequests();

        var model = (LeaveBalancesViewModel)((ViewResult)await new LeaveRequestsController(requests).Team(2025, "ed", true, 2, 37, CancellationToken.None)).Model!;

        Assert.Equal([(2025, "ed", (int?)null, true, 2, 20)], requests.TeamBalancesAsked);
        Assert.Equal((2, 20, 41), (model.Page, model.PageSize, model.Total));
        var link = model.Pager.For(3);
        Assert.Equal(("2025", "ed", "true", "20"), (link["year"], link["search"], link["includeInactive"], link["pageSize"]));
    }

    [Fact]
    public async Task TheTeamsLeaves_OfOneEmployee_ComeWithTheirBalance_AndThePagerKeepsTheEmployeeAndYear()
    {
        var requests = new FakeRequests();
        var controller = new LeaveRequestsController(requests);

        var one = (TeamLeavesViewModel)((ViewResult)await controller.TeamLeaves(5, 2025, 2, 50, CancellationToken.None)).Model!;
        var everyone = (TeamLeavesViewModel)((ViewResult)await controller.TeamLeaves(null, null, 0, 0, CancellationToken.None)).Model!;

        Assert.Equal([(5, 2025, 2, 50), ((int?)null, DateTime.Today.Year, 1, 20)], requests.TeamLeavesAsked);
        Assert.Equal((11m, 5), (one.Balance!.RemainingDays, one.EmployeeId));
        Assert.Equal(("5", "2025", "50"), (one.Pager.For(3)["employeeId"], one.Pager.For(3)["year"], one.Pager.For(3)["pageSize"]));
        Assert.Null(everyone.Balance);
        Assert.DoesNotContain("employeeId", everyone.Pager.For(2).Keys);
    }

    [Fact]
    public async Task ApplyingOnBehalf_FirstOffersTheEmployees_ThenTheFormForTheOneChosen_AndAnEmployeeNotOfferedIsA404()
    {
        var requests = new FakeRequests();
        var controller = new LeaveRequestsController(requests);

        var chooser = (LeaveFormViewModel)((ViewResult)await controller.Apply(null, "ed", CancellationToken.None)).Model!;
        var form = (LeaveFormViewModel)((ViewResult)await controller.Apply(5, null, CancellationToken.None)).Model!;

        Assert.Equal((false, "Ed Norton", "ed"), (chooser.HasEmployee, Assert.Single(chooser.Matches).Name, chooser.Search));
        Assert.Equal((true, 5, "Ed Norton", "E-5"), (form.HasEmployee, form.Input.EmployeeId, form.EmployeeName, form.EmployeeNumber));

        requests.Applicant = null;
        Assert.IsType<NotFoundResult>(await controller.Apply(9, null, CancellationToken.None));
    }

    [Fact]
    public async Task ApplyingOnBehalf_SendsTheLeave_AndGoesBackToTheQueue_OrShowsTheFormWithTheReason()
    {
        var requests = new FakeRequests();
        var controller = new LeaveRequestsController(requests) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData()) };
        var model = new LeaveFormViewModel { Input = new LeaveInput { EmployeeId = 5, LeaveType = "Sick", StartDate = new DateTime(2026, 4, 20), EndDate = new DateTime(2026, 4, 20) } };

        var sent = Assert.IsType<RedirectToActionResult>(await controller.Apply(model, CancellationToken.None));

        Assert.Equal(("Index", 5, "Sick"), (sent.ActionName, requests.Applied.Single().EmployeeId, requests.Applied[0].LeaveType));
        Assert.Contains("added", (string)controller.TempData["StatusMessage"]!);

        requests.Result = ApiSaveResult.Invalid(new Dictionary<string, string> { [nameof(LeaveInput.EmployeeId)] = "You can apply for a leave only for your direct reports." });
        var refused = Assert.IsType<ViewResult>(await controller.Apply(model, CancellationToken.None));

        Assert.Contains("direct reports", controller.ModelState["Input.EmployeeId"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Ed Norton", ((LeaveFormViewModel)refused.Model!).EmployeeName);
    }

    [Fact]
    public async Task ApplyingForADay_SendsAWholeDayLeave_AndGoesBackToTheDay_WithTheReasonWhenRefused()
    {
        var requests = new FakeRequests();
        var controller = new LeaveRequestsController(requests) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempData()) };
        var list = new RecordListContext { Status = "OpenExceptions", PageSize = 20, Position = 3 };

        var sent = Assert.IsType<RedirectToActionResult>(await controller.ApplyForDay(5, new DateTime(2026, 4, 1, 9, 0, 0), "Sick", CancellationToken.None, list));

        var leave = requests.Applied.Single();
        Assert.Equal((5, "Sick", new DateTime(2026, 4, 1), new DateTime(2026, 4, 1), false), (leave.EmployeeId, leave.LeaveType, leave.StartDate, leave.EndDate, leave.IsPartDay));
        Assert.Equal(("Day", "Records", 5, "2026-04-01"), (sent.ActionName, sent.ControllerName, sent.RouteValues!["employeeId"], sent.RouteValues["date"]));
        Assert.Equal("3", sent.RouteValues["position"]);
        Assert.Contains("leave was added", (string)controller.TempData["StatusMessage"]!);

        // No type chosen is an annual leave; a refusal says why and still returns to the day.
        requests.Result = ApiSaveResult.Invalid(new Dictionary<string, string> { [nameof(LeaveInput.StartDate)] = "The employee already has a leave on those days." });
        await controller.ApplyForDay(5, new DateTime(2026, 4, 1), null, CancellationToken.None);

        Assert.Equal("Annual", requests.Applied[1].LeaveType);
        Assert.Contains("already has a leave", (string)controller.TempData["ErrorMessage"]!);
    }

    [Fact]
    public async Task TheApplyAndApplicantClients_UseTheRoutesOfTheApi()
    {
        var created = new StubHttpHandler(HttpStatusCode.Created, """{"id":4}""");
        var sent = await new LeaveRequestsApiClient(created.CreateClient()).ApplyOnBehalfAsync(new LeaveInput { EmployeeId = 5, LeaveType = "Annual" }, CancellationToken.None);
        var found = new StubHttpHandler(HttpStatusCode.OK, """[{"id":5,"employeeNumber":"E-5","name":"Ed Norton"}]""");
        var applicants = await new LeaveRequestsApiClient(found.CreateClient()).FindApplicantsAsync(" ed ", CancellationToken.None);
        var all = new StubHttpHandler(HttpStatusCode.OK, "[]");
        await new LeaveRequestsApiClient(all.CreateClient()).FindApplicantsAsync(null, CancellationToken.None);
        var one = new StubHttpHandler(HttpStatusCode.OK, """{"id":5,"employeeNumber":"E-5","name":"Ed Norton"}""");
        var applicant = await new LeaveRequestsApiClient(one.CreateClient()).GetApplicantAsync(5, CancellationToken.None);
        var none = await new LeaveRequestsApiClient(new StubHttpHandler(HttpStatusCode.NotFound, string.Empty).CreateClient()).GetApplicantAsync(9, CancellationToken.None);

        Assert.Equal(("POST", "/api/leave-requests", 4), (created.Requests.Single().Method.Method, created.Requests.Single().RequestUri!.AbsolutePath, sent.Id));
        Assert.Equal("/api/leave-requests/employees?search=%20ed%20", found.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal("Ed Norton", Assert.Single(applicants).Name);
        Assert.Equal("/api/leave-requests/employees", all.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal(("/api/leave-requests/employees/5", "Ed Norton"), (one.Requests.Single().RequestUri!.AbsolutePath, applicant!.Name));
        Assert.Null(none);
    }

    [Fact]
    public async Task TheQueue_IsPagedByTheApi()
    {
        var model = (LeaveRequestsQueueViewModel)((ViewResult)await new LeaveRequestsController(new FakeRequests()).Index(0, 37, CancellationToken.None)).Model!;

        Assert.Equal((1, 20, 41), (model.Page, model.PageSize, model.Total));
    }

    [Fact]
    public async Task TheMyAndRequestsClients_UseTheRoutesOfTheApi()
    {
        var created = new StubHttpHandler(HttpStatusCode.Created, """{"id":9}""");
        var sent = await new MyApiClient(created.CreateClient()).RequestLeaveAsync(new LeaveInput { LeaveType = "Annual", StartDate = new DateTime(2026, 4, 20), EndDate = new DateTime(2026, 4, 20) }, CancellationToken.None);
        var list = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":20}""");
        await new MyApiClient(list.CreateClient()).ListLeaveRequestsAsync(2, 10, CancellationToken.None);
        var pending = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":20}""");
        await new LeaveRequestsApiClient(pending.CreateClient()).ListPendingAsync(3, 50, CancellationToken.None);
        var decided = new StubHttpHandler(HttpStatusCode.NoContent, string.Empty);
        var result = await new LeaveRequestsApiClient(decided.CreateClient()).DecideAsync(9, new LeaveRequestDecision { Approved = true }, CancellationToken.None);

        Assert.Equal((true, 9), (sent.Succeeded, sent.Id));
        Assert.Equal(("POST", "/api/me/leave-requests"), (created.Requests.Single().Method.Method, created.Requests.Single().RequestUri!.AbsolutePath));
        Assert.Equal("/api/me/leave-requests?page=2&pageSize=10", list.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal("/api/leave-requests/pending?page=3&pageSize=50", pending.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal(("POST", "/api/leave-requests/9/decision", true), (decided.Requests.Single().Method.Method, decided.Requests.Single().RequestUri!.AbsolutePath, result.Succeeded));
    }

    [Fact]
    public async Task TheHolidayCalendar_OffersTheYearsWithHolidays_AndTheYearShown()
    {
        var controller = new HolidayCalendarController(new FakeMy());

        var model = (MyHolidaysViewModel)((ViewResult)await controller.Index(2031, CancellationToken.None)).Model!;

        Assert.Equal(2031, model.Year);
        Assert.Equal(new[] { 2025, 2026, DateTime.Today.Year, 2031 }.Distinct().Order(), model.Years);
    }

    [Fact]
    public async Task TheHolidaysClient_AsksForAYear_AndMapsAnErrorOntoTheField()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK, """[{"id":1,"date":"2026-05-01T00:00:00","name":"Labour Day","isProvisional":false}]""");
        var client = new HolidaysApiClient(handler.CreateClient());

        var holidays = await client.ListAsync(2026, CancellationToken.None);

        Assert.Equal("/api/holidays?year=2026", handler.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal(("Labour Day", false), (Assert.Single(holidays).Name, holidays[0].IsProvisional));

        var refused = new HolidaysApiClient(new StubHttpHandler(HttpStatusCode.BadRequest, """{"errors":{"Date":["2026-05-01 already has a holiday (Labour Day)."]}}""").CreateClient());
        var result = await refused.CreateAsync(new HolidayInput { Date = new DateTime(2026, 5, 1), Name = "Again" }, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains(nameof(HolidayInput.Date), result.Errors.Keys);
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private sealed class FakeLeavesClient : ILeavesApiClient
    {
        public List<(int Year, string? Search, bool IncludeInactive, int Page, int PageSize)> BalancesAsked { get; } = [];

        public Task<PagedResult<LeaveBalanceItem>> ListBalancesAsync(int year, string? search, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken)
        {
            BalancesAsked.Add((year, search, includeInactive, page, pageSize));
            return Task.FromResult(new PagedResult<LeaveBalanceItem>
            {
                Items = [new LeaveBalanceItem { EmployeeId = 7, EmployeeNumber = "E-1", Year = year }],
                Total = 1,
                Page = page,
                PageSize = pageSize,
            });
        }

        public Task<PagedResult<LeaveListItem>> ListAsync(int? employeeId, string? search, DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LeaveListItem?> GetAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiSaveResult> CreateAsync(LeaveInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiSaveResult> UpdateAsync(int id, LeaveInput input, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiSaveResult> DeleteAsync(int id, CancellationToken cancellationToken) => Task.FromResult(ApiSaveResult.Success(id));
    }

    private sealed class FakeRequests : ILeaveRequestsApiClient
    {
        public List<(int Id, bool Approved, string? Note)> Decided { get; } = [];

        public ApiSaveResult Result { get; set; } = ApiSaveResult.Success(7);

        public List<LeaveInput> Applied { get; } = [];

        public EmployeeLookupItem? Applicant { get; set; } = new() { Id = 5, EmployeeNumber = "E-5", Name = "Ed Norton" };

        public List<(int Year, string? Search, int? EmployeeId, bool IncludeInactive, int Page, int PageSize)> TeamBalancesAsked { get; } = [];

        public List<(int? EmployeeId, int Year, int Page, int PageSize)> TeamLeavesAsked { get; } = [];

        public Task<PagedResult<LeaveBalanceItem>> ListTeamBalancesAsync(int year, string? search, int? employeeId, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken)
        {
            TeamBalancesAsked.Add((year, search, employeeId, includeInactive, page, pageSize));
            LeaveBalanceItem[] items = employeeId is { } id ? [new() { EmployeeId = id, EmployeeName = "Ed Norton", Year = year, AllowedDays = 15, TakenDays = 4, RemainingDays = 11 }] : [];
            return Task.FromResult(new PagedResult<LeaveBalanceItem> { Items = items, Total = 41, Page = page, PageSize = pageSize });
        }

        public Task<PagedResult<LeaveListItem>> ListTeamLeavesAsync(int? employeeId, int year, int page, int pageSize, CancellationToken cancellationToken)
        {
            TeamLeavesAsked.Add((employeeId, year, page, pageSize));
            return Task.FromResult(new PagedResult<LeaveListItem> { Items = [], Total = 41, Page = page, PageSize = pageSize });
        }

        public Task<ApiSaveResult> ApplyOnBehalfAsync(LeaveInput input, CancellationToken cancellationToken)
        {
            Applied.Add(input);
            return Task.FromResult(Result);
        }

        public Task<IReadOnlyList<EmployeeLookupItem>> FindApplicantsAsync(string? search, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EmployeeLookupItem>>(Applicant is null ? [] : [Applicant]);

        public Task<EmployeeLookupItem?> GetApplicantAsync(int employeeId, CancellationToken cancellationToken) => Task.FromResult(Applicant);

        public Task<PagedResult<LeaveRequestItem>> ListPendingAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<LeaveRequestItem> { Items = [], Total = 41, Page = page, PageSize = pageSize });

        public Task<ApiSaveResult> DecideAsync(int id, LeaveRequestDecision decision, CancellationToken cancellationToken)
        {
            Decided.Add((id, decision.Approved, decision.Note));
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeMy : IMyApiClient
    {
        public List<(string? Type, int Page, int PageSize)> LeavesAsked { get; } = [];

        public List<LeaveInput> Requested { get; } = [];

        public ApiSaveResult RequestResult { get; set; } = ApiSaveResult.Success(1);

        public Task<PagedResult<LeaveListItem>> ListLeavesAsync(DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken)
        {
            LeavesAsked.Add((type, page, pageSize));
            return Task.FromResult(new PagedResult<LeaveListItem> { Items = [], Total = 0, Page = page, PageSize = pageSize });
        }

        public Task<ApiSaveResult> RequestLeaveAsync(LeaveInput input, CancellationToken cancellationToken)
        {
            Requested.Add(input);
            return Task.FromResult(RequestResult);
        }

        public Task<PagedResult<LeaveRequestItem>> ListLeaveRequestsAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<LeaveRequestItem> { Items = [new LeaveRequestItem { Id = 1, Status = "Pending" }], Total = 41, Page = page, PageSize = pageSize });

        public Task<LeaveBalanceItem> GetLeaveBalanceAsync(int year, CancellationToken cancellationToken) =>
            Task.FromResult(new LeaveBalanceItem { EmployeeId = 1, Year = year });

        public Task<IReadOnlyList<HolidayItem>> ListHolidaysAsync(int year, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HolidayItem>>([]);

        public Task<IReadOnlyList<int>> ListHolidayYearsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>([2026, 2025]);
    }
}
