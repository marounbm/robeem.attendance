using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using robeem.Api.Controllers;
using robeem.Api.Security;
using robeem.Application.Attendance;
using robeem.Application.Common;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;
using robeem.DataModel;

namespace robeem.Tests.Api;

/// <summary>
/// The role checks of the Api (P12, study §16.5): real requests through the real controllers and
/// their [Authorize] attributes, on an in-memory server, with the application services faked.
/// The signed-in user is set by headers, standing in for the claims of a validated token.
/// </summary>
public sealed class ApiAuthorizationTests : IAsyncDisposable
{
    private readonly FakeCorrectionService _corrections = new();
    private readonly FakeDayCorrections _days = new();
    private readonly FakePayroll _payroll = new();
    private readonly FakeExceptions _exceptions = new();
    private readonly FakeExceptionGroups _exceptionGroups = new();
    private readonly FakeReviews _reviews = new();
    private readonly FakeApprovals _approvals = new();
    private readonly TestApi _api;

    public ApiAuthorizationTests()
    {
        _api = TestApi.Start(services =>
        {
            services.AddSingleton<IAttendanceExceptionQuery>(_exceptions);
            services.AddSingleton<IAttendanceExceptionService>(_exceptions);
            services.AddSingleton<IAttendanceExceptionGroupQuery>(_exceptionGroups);
            services.AddSingleton<IAttendanceExceptionGroupService>(_exceptionGroups);
            services.AddSingleton<IAttendanceReviewService>(_reviews);
            services.AddSingleton<IAttendanceApprovalService>(_approvals);
            services.AddSingleton<IAttendanceCorrectionService>(_corrections);
            services.AddSingleton<IAttendanceDayCorrectionService>(_days);
            services.AddSingleton<IPayrollAttendanceExtract>(_payroll);
            services.AddSingleton<IPayrollApprovedPageService, PayrollApprovedPageService>();
            services.AddSingleton<IIntegrationHealthService, FakeHealth>();
            services.AddSingleton<IAttendanceAuditTrail, FakeAudit>();
        });
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task AnEmployee_CanNotCallTheDecisionEndpoint()
    {
        var response = await DecideAsync(As(7, AttendanceRoles.Employee));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_corrections.Decisions);
    }

    [Fact]
    public async Task AnEmployee_CanNotListTheApproversQueue()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=Manager", As(7, AttendanceRoles.Employee))).StatusCode);
    }

    [Fact]
    public async Task APayrollAdministrator_CanReadTheApprovedRecords_ButNotDecideACorrection()
    {
        var payroll = As(null, AttendanceRoles.PayrollAdministrator);

        var approved = await Send(HttpMethod.Get, "api/attendance/payroll/approved?from=2026-10-05&to=2026-10-11", payroll);
        var decision = await DecideAsync(payroll);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal((new DateTime(2026, 10, 5), new DateTime(2026, 10, 11)), _payroll.LastRange);
        Assert.Equal(HttpStatusCode.Forbidden, decision.StatusCode);
        Assert.Empty(_corrections.Decisions);
    }

    [Theory]
    [InlineData(AttendanceRoles.Employee)]
    [InlineData(AttendanceRoles.Manager)]
    [InlineData(AttendanceRoles.HRAdministrator)]
    [InlineData(AttendanceRoles.IntegrationAdministrator)]
    public async Task AnyoneElse_CanNotReadThePayrollGate(string role)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/payroll/approved?from=2026-10-05&to=2026-10-11", As(7, role))).StatusCode);
        Assert.Null(_payroll.LastRange);
    }

    [Fact]
    public async Task APayrollRequestWithAReversedPeriod_IsRefusedAs400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "api/attendance/payroll/approved?from=2026-10-11&to=2026-10-05", As(null, AttendanceRoles.PayrollAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "api/attendance/payroll/approved/page?from=2026-10-11&to=2026-10-05", As(null, AttendanceRoles.PayrollAdministrator))).StatusCode);
    }

    [Theory]
    [InlineData("api/attendance/payroll/approved")]
    [InlineData("api/attendance/payroll/approved?employee=%20")]
    [InlineData("api/attendance/payroll/approved?from=2026-10-01&employee=E-1")]
    [InlineData("api/attendance/payroll/approved/page")]
    [InlineData("api/attendance/payroll/approved/page?to=2026-10-31")]
    public async Task APayrollRequestNeedsAnEmployeeOrBothDates_ElseItIsRefusedAs400(string url)
    {
        var response = await Send(HttpMethod.Get, url, As(null, AttendanceRoles.PayrollAdministrator));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(_payroll.LastRange);
    }

    [Theory]
    [InlineData("api/attendance/payroll/approved?employee=E-1")]
    [InlineData("api/attendance/payroll/approved/page?employee=E-1&page=1&pageSize=20")]
    public async Task AnEmployeeAlone_ReadsEveryDateOfThatEmployee(string url)
    {
        var response = await Send(HttpMethod.Get, url, As(null, AttendanceRoles.PayrollAdministrator));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((PayrollApprovedPageService.AllDatesStart, PayrollApprovedPageService.AllDatesEnd), _payroll.LastRange);
        Assert.Equal("E-1", _payroll.LastEmployee);
    }

    [Fact]
    public async Task ThePayrollPage_IsForPayrollAdministratorsOnly_AndReadsTheSameGate()
    {
        const string url = "api/attendance/payroll/approved/page?from=2026-10-05&to=2026-10-11&page=1&pageSize=20";

        var page = await Send(HttpMethod.Get, url, As(null, AttendanceRoles.PayrollAdministrator));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal((new DateTime(2026, 10, 5), new DateTime(2026, 10, 11)), _payroll.LastRange);

        _payroll.Reset();
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, url, As(7, AttendanceRoles.HRAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, url, null)).StatusCode);
        Assert.Null(_payroll.LastRange);
    }

    [Fact]
    public async Task ANobody_IsNotAuthenticated()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await DecideAsync(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "api/attendance/payroll/approved?from=2026-10-05&to=2026-10-11", null)).StatusCode);
    }

    [Fact]
    public async Task AManager_DecidesAsThemselves_AndTheBodyCanNotMakeThemHr()
    {
        var response = await DecideAsync(As(12, AttendanceRoles.Manager), approved: true, isHr: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((5, 12, true, false), Assert.Single(_corrections.Decisions));
    }

    [Fact]
    public async Task AnHrAdministrator_DecidesAsHr()
    {
        await DecideAsync(As(13, AttendanceRoles.HRAdministrator), approved: true, isHr: false);

        Assert.Equal((5, 13, true, true), Assert.Single(_corrections.Decisions));
    }

    [Fact]
    public async Task AUserWithBothRoles_SaysWhichTheyDecideAs()
    {
        var both = As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator);

        await DecideAsync(both, approved: true, isHr: false);
        await DecideAsync(both, approved: false, isHr: true);

        Assert.Equal([(5, 14, true, false), (5, 14, false, true)], _corrections.Decisions);
    }

    [Fact]
    public async Task AnApproverWithoutAnEmployeeIdentity_IsRefused()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await DecideAsync(As(null, AttendanceRoles.Manager))).StatusCode);
        Assert.Empty(_corrections.Decisions);
    }

    [Fact]
    public async Task AManager_SeesOnlyTheirOwnQueue()
    {
        var manager = As(12, AttendanceRoles.Manager);

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=Manager", manager)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=HR", manager)).StatusCode);
    }

    [Fact]
    public async Task TheQueue_IsAskedForTheAuthenticatedUser_NotForWhoeverTheCallerNames()
    {
        await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=Manager&approverEmployeeId=999", As(12, AttendanceRoles.Manager));
        await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=HR", As(13, AttendanceRoles.HRAdministrator));

        Assert.Equal([(CorrectionApprover.Manager, 12), (CorrectionApprover.HR, 13)], _corrections.Lists);
    }

    [Fact]
    public async Task HrWithoutAnEmployeeIdentity_CanLookAtTheHrQueues_ButNotDecide_NorLookAtAManagersQueue()
    {
        // The Development stand-in user (every role, no employee) is in this position until someone is chosen in "act as".
        var hr = As(null, AttendanceRoles.HRAdministrator);
        var standIn = As(null, AttendanceRoles.Employee, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator);

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=HR", hr)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/attendance/reviews/pending", hr)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=Manager", standIn)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DecideAsync(hr)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/reviews/5/decision", hr, new { approved = true })).StatusCode);

        Assert.Equal([(CorrectionApprover.HR, 0)], _corrections.Lists);
        Assert.Equal([(0, true)], _reviews.Lists);
        Assert.Empty(_corrections.Decisions);
        Assert.Empty(_reviews.Decisions);
    }

    [Fact]
    public async Task AnApproverWithoutAnEmployeeIdentity_CanNotListAQueue()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/corrections/pending?awaiting=Manager", As(null, AttendanceRoles.Manager))).StatusCode);
        Assert.Empty(_corrections.Lists);
    }

    [Fact]
    public async Task Exceptions_AreListedForTheUsersOwnRoles_NotForWhatTheCallerClaims()
    {
        await Send(HttpMethod.Get, "api/attendance/exceptions?employeeId=5", As(7, AttendanceRoles.Employee));
        await Send(HttpMethod.Get, "api/attendance/exceptions", As(12, AttendanceRoles.Manager, AttendanceRoles.Employee));
        await Send(HttpMethod.Get, "api/attendance/exceptions?status=closed&take=20", As(13, AttendanceRoles.HRAdministrator));

        Assert.Equal(
            [
                (new ExceptionViewer(7, true, false, false), 5, ExceptionStatusFilter.Active),
                (new ExceptionViewer(12, true, true, false), null, ExceptionStatusFilter.Active),
                (new ExceptionViewer(13, false, false, true), null, ExceptionStatusFilter.Closed),
            ],
            _exceptions.Calls.Select(c => (c.Viewer, c.Filter.EmployeeId, c.Filter.Status)));
        Assert.Equal(20, _exceptions.Calls[2].Filter.Take);
    }

    [Fact]
    public async Task Exceptions_AreListedForHrWithoutAnEmployeeLink_ButNotForAnEmployeeOrManagerWithout()
    {
        // The Development stand-in user (every role, no employee) is HR for this purpose; its other roles add no scope.
        var hr = await Send(HttpMethod.Get, "api/attendance/exceptions", As(null, AttendanceRoles.HRAdministrator));
        var standIn = await Send(HttpMethod.Get, "api/attendance/exceptions", As(null, AttendanceRoles.Employee, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator));
        var manager = await Send(HttpMethod.Get, "api/attendance/exceptions", As(null, AttendanceRoles.Manager));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden), (hr.StatusCode, standIn.StatusCode, manager.StatusCode));
        Assert.Equal(
            [new ExceptionViewer(0, false, false, true), new ExceptionViewer(0, false, false, true)],
            _exceptions.Calls.Select(c => c.Viewer));
    }

    [Fact]
    public async Task Exceptions_AreNotForPayrollOrIntegrationAdministrators_NorForSomeoneWithNoEmployeeIdentity_NorABadStatus()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/exceptions", As(7, AttendanceRoles.PayrollAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/exceptions", As(7, AttendanceRoles.IntegrationAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/exceptions", As(null, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "api/attendance/exceptions?status=nonsense", As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "api/attendance/exceptions", null)).StatusCode);
        Assert.Empty(_exceptions.Calls);
    }

    [Fact]
    public async Task TheReviewQueue_IsAskedForTheAuthenticatedUser_AndHrSeesEveryone()
    {
        await Send(HttpMethod.Get, "api/attendance/reviews/pending", As(12, AttendanceRoles.Manager));
        await Send(HttpMethod.Get, "api/attendance/reviews/pending", As(13, AttendanceRoles.HRAdministrator));

        Assert.Equal([(12, false), (13, true)], _reviews.Lists);
    }

    [Fact]
    public async Task TheReviewQueue_PassesTheFilterAndThePageOn_AndRefusesAnUnknownReason()
    {
        var manager = As(12, AttendanceRoles.Manager);

        var ok = await Send(HttpMethod.Get, "api/attendance/reviews/pending?employeeId=5&from=2026-04-01&to=2026-04-30&reason=overtime&page=3&pageSize=50", manager);
        var refused = await Send(HttpMethod.Get, "api/attendance/reviews/pending?reason=Nope", manager);
        await Send(HttpMethod.Get, "api/attendance/reviews/pending?page=-2", manager);

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(new ReviewFilter(5, new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), ReviewReason.Overtime, 3, 50), _reviews.Filters[0]);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("reason", await refused.Content.ReadAsStringAsync());

        // The refused call never reached the service; a page before the first is page 1.
        Assert.Equal(2, _reviews.Filters.Count);
        Assert.Equal(1, _reviews.Filters[1].Page);
    }

    [Fact]
    public async Task AcceptingAnException_IsForApproversOnly_WithAnEmployeeIdentity()
    {
        var body = new { reason = "Covered the phones" };

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/exceptions/5/accept", As(7, AttendanceRoles.Employee), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/exceptions/5/accept", As(7, AttendanceRoles.PayrollAdministrator), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/exceptions/5/accept", As(null, AttendanceRoles.Manager), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "api/attendance/exceptions/5/accept", null, body)).StatusCode);
        Assert.Empty(_exceptions.Accepted);
    }

    [Fact]
    public async Task AnException_IsAcceptedAsTheUser_InTheirRole_WithTheReason()
    {
        var first = await Send(HttpMethod.Post, "api/attendance/exceptions/5/accept", As(12, AttendanceRoles.Manager), new { reason = "Covered the phones", isHrDecision = true });
        await Send(HttpMethod.Post, "api/attendance/exceptions/6/accept", As(13, AttendanceRoles.HRAdministrator), new { reason = "Agreed with the employee" });
        await Send(HttpMethod.Post, "api/attendance/exceptions/7/accept", As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator), new { reason = "Policy exception", isHrDecision = true });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(
            [(5, 12, false, "Covered the phones"), (6, 13, true, "Agreed with the employee"), (7, 14, true, "Policy exception")],
            _exceptions.Accepted);
    }

    [Fact]
    public async Task ExceptionGroups_AreListedForTheUsersOwnRoles_PagedAndNotForOtherRoles()
    {
        await Send(HttpMethod.Get, "api/attendance/exception-groups?employeeId=5&page=2&pageSize=50", As(7, AttendanceRoles.Employee));
        await Send(HttpMethod.Get, "api/attendance/exception-groups?status=closed&page=-3", As(13, AttendanceRoles.HRAdministrator));

        Assert.Equal(
            [
                (new ExceptionViewer(7, true, false, false), 5, ExceptionStatusFilter.Active, 2, 50),
                (new ExceptionViewer(13, false, false, true), null, ExceptionStatusFilter.Closed, 1, 0),
            ],
            _exceptionGroups.Calls.Select(c => (c.Viewer, c.Filter.EmployeeId, c.Filter.Status, c.Filter.Page, c.Filter.PageSize)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/exception-groups", As(7, AttendanceRoles.PayrollAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/exception-groups", As(null, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "api/attendance/exception-groups?status=nonsense", As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "api/attendance/exception-groups", null)).StatusCode);
        Assert.Equal(2, _exceptionGroups.Calls.Count);
    }

    [Fact]
    public async Task AcceptingAGroup_IsForApproversOnly_AndIsDoneAsTheUser_InTheirRole_WithTheReason()
    {
        var body = new { reason = "Covered the phones" };

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/exception-groups/5/accept", As(7, AttendanceRoles.Employee), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/exception-groups/5/accept", As(null, AttendanceRoles.Manager), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "api/attendance/exception-groups/5/accept", null, body)).StatusCode);
        Assert.Empty(_exceptionGroups.Accepted);

        var first = await Send(HttpMethod.Post, "api/attendance/exception-groups/5/accept", As(12, AttendanceRoles.Manager), new { reason = "Covered the phones", isHrDecision = true });
        await Send(HttpMethod.Post, "api/attendance/exception-groups/6/accept", As(13, AttendanceRoles.HRAdministrator), new { reason = "Agreed" });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal([(5, 12, false, "Covered the phones"), (6, 13, true, "Agreed")], _exceptionGroups.Accepted);
    }

    [Fact]
    public async Task Reviews_AreForApproversOnly_WithAnEmployeeIdentity()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/reviews/pending", As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/reviews/pending", As(7, AttendanceRoles.PayrollAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/reviews/5/decision", As(7, AttendanceRoles.Employee), new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/reviews/pending", As(null, AttendanceRoles.Manager))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/reviews/5/decision", As(null, AttendanceRoles.Manager), new { approved = true })).StatusCode);
        Assert.Empty(_reviews.Decisions);
        Assert.Empty(_reviews.Lists);
    }

    [Fact]
    public async Task AReviewDecision_IsMadeAsTheUser_InTheirRole_WithTheReason()
    {
        await Send(HttpMethod.Post, "api/attendance/reviews/5/decision", As(12, AttendanceRoles.Manager), new { approved = false, reason = "Not authorised.", isHrDecision = true });
        await Send(HttpMethod.Post, "api/attendance/reviews/6/decision", As(13, AttendanceRoles.HRAdministrator), new { approved = true });
        await Send(HttpMethod.Post, "api/attendance/reviews/7/decision", As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator), new { approved = true, isHrDecision = true });

        Assert.Equal(
            [(5, 12, false, false, "Not authorised."), (6, 13, true, true, null), (7, 14, true, true, null)],
            _reviews.Decisions);
    }

    [Fact]
    public async Task Approvals_AreForApproversOnly_WithAnEmployeeIdentity()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(7, AttendanceRoles.PayrollAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/approvals/5/decision", As(7, AttendanceRoles.Employee), new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(null, AttendanceRoles.Manager))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/approvals/5/decision", As(null, AttendanceRoles.Manager), new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "api/attendance/approvals/pending", null)).StatusCode);
        Assert.Empty(_approvals.Decisions);
        Assert.Empty(_approvals.Lists);
    }

    [Fact]
    public async Task TheApprovalQueue_IsAskedForTheAuthenticatedUsersRoles_AndHrNeedsNoEmployee()
    {
        await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(12, AttendanceRoles.Manager));
        await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(13, AttendanceRoles.HRAdministrator));
        await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(null, AttendanceRoles.HRAdministrator));
        await Send(HttpMethod.Get, "api/attendance/approvals/pending", As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator));

        Assert.Equal([(12, true, false), (13, false, true), (0, false, true), (14, true, true)], _approvals.Lists);
    }

    [Fact]
    public async Task TheApprovalQueue_PassesTheFilterAndThePageOn_AndRefusesAnUnknownTypeOrReason()
    {
        var manager = As(12, AttendanceRoles.Manager);

        var ok = await Send(HttpMethod.Get, "api/attendance/approvals/pending?employeeId=5&from=2026-04-01&to=2026-04-30&type=review&reason=overtime&page=3&pageSize=50", manager);
        var badType = await Send(HttpMethod.Get, "api/attendance/approvals/pending?type=Nope", manager);
        var badReason = await Send(HttpMethod.Get, "api/attendance/approvals/pending?reason=Nope", manager);
        await Send(HttpMethod.Get, "api/attendance/approvals/pending?page=-2", manager);

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(new ApprovalFilter(5, new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), AttendanceApprovalType.Review, ReviewReason.Overtime, 3, 50), _approvals.Filters[0]);
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
        Assert.Contains("type", await badType.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, badReason.StatusCode);
        Assert.Contains("reason", await badReason.Content.ReadAsStringAsync());

        // The refused calls never reached the service; a page before the first is page 1.
        Assert.Equal(2, _approvals.Filters.Count);
        Assert.Equal(1, _approvals.Filters[1].Page);
    }

    [Fact]
    public async Task AnApprovalDecision_IsMadeAsTheUser_InTheirRole_WithTheReason_AndTheKindIsAnswered()
    {
        var first = await Send(HttpMethod.Post, "api/attendance/approvals/5/decision", As(12, AttendanceRoles.Manager), new { approved = false, reason = "Not authorised.", isHrDecision = true });
        await Send(HttpMethod.Post, "api/attendance/approvals/6/decision", As(13, AttendanceRoles.HRAdministrator), new { approved = true });
        await Send(HttpMethod.Post, "api/attendance/approvals/7/decision", As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator), new { approved = true, isHrDecision = true });
        await Send(HttpMethod.Post, "api/attendance/approvals/8/decision", As(14, AttendanceRoles.Manager, AttendanceRoles.HRAdministrator), new { approved = true });

        Assert.Equal(
            [(5, 12, false, false, "Not authorised."), (6, 13, true, true, null), (7, 14, true, true, null), (8, 14, true, false, null)],
            _approvals.Decisions);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("\"type\":\"Review\"", await first.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnApprovalDecision_ThatIsRefused_ShowsItsMessages_AndAnUnknownOneIs404()
    {
        _approvals.Next = ApprovalResult.Invalid(ApprovalErrorKeys.Approval, "The correction is Applied, not waiting for a decision.");
        var refused = await Send(HttpMethod.Post, "api/attendance/approvals/5/decision", As(12, AttendanceRoles.Manager), new { approved = true });
        _approvals.Next = ApprovalResult.Missing();
        var missing = await Send(HttpMethod.Post, "api/attendance/approvals/9999/decision", As(12, AttendanceRoles.Manager), new { approved = true });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("not waiting for a decision", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AnEmployee_ProposesAsThemselves_NotAsTheBodySays()
    {
        var response = await Send(HttpMethod.Post, "api/attendance/corrections", As(7, AttendanceRoles.Employee), new { exceptionId = 3, proposedValue = "2026-10-05T12:00:00", justification = "Reader missed it", requestedByEmployeeId = 999 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(7, Assert.Single(_corrections.Proposals));
    }

    [Fact]
    public async Task AnEmployee_ProposesAChangeOfTypeAsThemselves_WhenTheRequestNamesAType_AndATimeOtherwise()
    {
        var change = await Send(HttpMethod.Post, "api/attendance/corrections", As(7, AttendanceRoles.Employee), new { exceptionId = 3, newEventType = "CheckIn", justification = "I came back from lunch", requestedByEmployeeId = 999 });
        var missing = await Send(HttpMethod.Post, "api/attendance/corrections", As(7, AttendanceRoles.Employee), new { exceptionId = 4, proposedValue = "2026-10-05T12:00:00", justification = "Reader missed it" });
        var manager = await Send(HttpMethod.Post, "api/attendance/corrections", As(12, AttendanceRoles.Manager), new { exceptionId = 3, newEventType = "CheckIn", justification = "x" });

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.Forbidden), (change.StatusCode, missing.StatusCode, manager.StatusCode));
        Assert.Equal([(3, "CheckIn", 7)], _corrections.TypeChanges);
        Assert.Equal([7], _corrections.Proposals);
    }

    [Fact]
    public async Task TheDayCorrection_IsAlwaysSentAsTheSignedInUser_ForTheirOwnDayUnlessAnotherEmployeeIsNamed()
    {
        var own = new { date = "2026-10-05", justification = "Because", edits = new[] { new { action = "Ignore", transactionId = 4 } } };

        var read = await Send(HttpMethod.Get, "api/attendance/corrections/day?date=2026-10-05", As(7, AttendanceRoles.Employee));
        var sent = await Send(HttpMethod.Post, "api/attendance/corrections/day", As(7, AttendanceRoles.Employee), own);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Created), (read.StatusCode, sent.StatusCode));
        Assert.Equal([(7, new DateTime(2026, 10, 5), new ExceptionViewer(7, true, false, false))], _days.Reads);
        var proposal = Assert.Single(_days.Proposals);
        Assert.Equal((7, new ExceptionViewer(7, true, false, false), "Because"), (proposal.EmployeeId, proposal.RequestedBy, proposal.Request.Justification));
        Assert.Equal("Ignore", Assert.Single(proposal.Request.Edits).Action);

        // Naming another employee is passed on with who is asking and the roles they hold: the service decides whether they may.
        var named = new { date = "2026-10-05", justification = "Because", employeeId = 999, edits = new[] { new { action = "Ignore", transactionId = 4 } } };
        Assert.Equal(HttpStatusCode.Created, (await Send(HttpMethod.Post, "api/attendance/corrections/day", As(7, AttendanceRoles.Employee), named)).StatusCode);
        Assert.Equal((999, new ExceptionViewer(7, true, false, false)), (_days.Proposals[1].EmployeeId, _days.Proposals[1].RequestedBy));

        foreach (var other in new[] { As(7, AttendanceRoles.PayrollAdministrator), As(null, AttendanceRoles.Employee), null })
        {
            var expected = other is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            Assert.Equal(expected, (await Send(HttpMethod.Get, "api/attendance/corrections/day?date=2026-10-05", other)).StatusCode);
            Assert.Equal(expected, (await Send(HttpMethod.Post, "api/attendance/corrections/day", other, own)).StatusCode);
        }

        Assert.Single(_days.Reads);
        Assert.Equal(2, _days.Proposals.Count);
    }

    [Fact]
    public async Task AManagerAndHr_CanOpenAndSendAnotherEmployeesDay_AsThemselves_WithTheRolesTheyHold()
    {
        var body = new { date = "2026-10-05", justification = "Because", employeeId = 7, edits = new[] { new { action = "Ignore", transactionId = 4 } } };

        var read = await Send(HttpMethod.Get, "api/attendance/corrections/day?date=2026-10-05&employeeId=7", As(12, AttendanceRoles.Manager));
        var sent = await Send(HttpMethod.Post, "api/attendance/corrections/day", As(12, AttendanceRoles.Manager), body);
        var byHr = await Send(HttpMethod.Post, "api/attendance/corrections/day", As(13, AttendanceRoles.HRAdministrator, AttendanceRoles.Employee), body);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.Created), (read.StatusCode, sent.StatusCode, byHr.StatusCode));
        Assert.Equal([(7, new DateTime(2026, 10, 5), new ExceptionViewer(12, false, true, false))], _days.Reads);
        Assert.Equal(
            [(7, new ExceptionViewer(12, false, true, false)), (7, new ExceptionViewer(13, true, false, true))],
            _days.Proposals.Select(p => (p.EmployeeId, p.RequestedBy)));
    }

    [Fact]
    public async Task AManagerWhoIsNotAlsoAnEmployee_CanNotPropose_AndAnEmployeeWithoutAnIdentityCanNot_Either()
    {
        var body = new { exceptionId = 3, proposedValue = "2026-10-05T12:00:00", justification = "x" };

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/corrections", As(12, AttendanceRoles.Manager), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "api/attendance/corrections", As(null, AttendanceRoles.Employee), body)).StatusCode);
        Assert.Empty(_corrections.Proposals);
    }

    [Fact]
    public async Task TheAuditEndpoint_IsForHrOnly()
    {
        // The integration endpoints, health included, are in IntegrationsEndpointTests.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/attendance/audit", As(1, AttendanceRoles.HRAdministrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/audit", As(1, AttendanceRoles.Manager))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/attendance/audit", As(1, AttendanceRoles.PayrollAdministrator))).StatusCode);
    }

    [Fact]
    public async Task TheHrScreensEndpoints_NeedTheHrRole()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/employees", As(7, AttendanceRoles.Employee))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "api/schedules", As(7, AttendanceRoles.Manager))).StatusCode);
    }

    [Fact]
    public void EveryActionOfTheApi_NamesItsRoles_ExceptTheTenantPicker()
    {
        var controllers = typeof(AttendanceCorrectionsController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract && t != typeof(TenantsController) && t != typeof(DevelopmentActorsController))
            .ToList();
        Assert.NotEmpty(controllers);

        // The webhook has no signed-in user by design: the sender proves itself with its connection's credential, and is anonymous otherwise.
        Assert.Contains(typeof(AttendanceWebhookController), controllers);
        controllers.Remove(typeof(AttendanceWebhookController));
        Assert.NotNull(typeof(AttendanceWebhookController).GetCustomAttribute<AllowAnonymousAttribute>());

        // An office agent is a program on the customer's network: it has no user and proves itself by its token (AgentApiTests).
        Assert.Contains(typeof(AttendanceAgentController), controllers);
        controllers.Remove(typeof(AttendanceAgentController));
        Assert.NotNull(typeof(AttendanceAgentController).GetCustomAttribute<AllowAnonymousAttribute>());

        // The catalog is read by other tenants' Apis, services with no user: it is guarded by the catalog service key instead (CatalogRemoteReadTests).
        Assert.Contains(typeof(CatalogController), controllers);
        controllers.Remove(typeof(CatalogController));
        Assert.NotNull(typeof(CatalogController).GetCustomAttribute<CatalogServiceKeyAttribute>());

        // An action is covered when its class or the action itself carries [Authorize(Roles = ...)].
        var unprotected = controllers
            .SelectMany(c => c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m => (Controller: c, Action: m)))
            .Where(x => !x.Controller.GetCustomAttributes<AuthorizeAttribute>().Concat(x.Action.GetCustomAttributes<AuthorizeAttribute>()).Any(a => !string.IsNullOrEmpty(a.Roles)))
            .Select(x => $"{x.Controller.Name}.{x.Action.Name}");

        Assert.Empty(unprotected);
    }

    private static string As(int? employeeId, params string[] roles) => TestApi.As(employeeId, roles);

    private Task<HttpResponseMessage> DecideAsync(string? user, bool approved = true, bool isHr = false) =>
        Send(HttpMethod.Post, "api/attendance/corrections/5/decision", user, new { approved, isHrDecision = isHr });

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? user, object? body = null) =>
        _api.Send(method, url, user, body);

    private sealed class FakeCorrectionService : IAttendanceCorrectionService
    {
        public List<(int CorrectionId, int DecidedBy, bool Approved, bool AsHr)> Decisions { get; } = [];

        public List<int> Proposals { get; } = [];

        public List<(int ExceptionId, string NewEventType, int RequestedBy)> TypeChanges { get; } = [];

        public List<(CorrectionApprover Approver, int ApproverId)> Lists { get; } = [];

        public Task<CorrectionResult> ProposeTypeChangeAsync(int exceptionId, string newEventType, string justification, int requestedByEmployeeId, CancellationToken cancellationToken)
        {
            TypeChanges.Add((exceptionId, newEventType, requestedByEmployeeId));
            return Task.FromResult(CorrectionResult.Success(2, AttendanceApprovalStatus.Pending, AttendanceExceptionStatus.PendingCorrection));
        }

        public Task<CorrectionResult> ProposeCorrectionAsync(int exceptionId, DateTime proposedValue, string justification, int requestedByEmployeeId, CancellationToken cancellationToken)
        {
            Proposals.Add(requestedByEmployeeId);
            return Task.FromResult(CorrectionResult.Success(1, AttendanceApprovalStatus.Pending, AttendanceExceptionStatus.PendingCorrection));
        }

        public Task<CorrectionResult> DecideCorrectionAsync(int correctionId, int decidedByUserId, bool approved, bool isHrDecision, CancellationToken cancellationToken)
        {
            Decisions.Add((correctionId, decidedByUserId, approved, isHrDecision));
            return Task.FromResult(CorrectionResult.Success(correctionId, AttendanceApprovalStatus.Applied, AttendanceExceptionStatus.Closed));
        }

        public Task<IReadOnlyList<CorrectionListItem>> ListPendingAsync(CorrectionApprover approver, int approverEmployeeId, CancellationToken cancellationToken)
        {
            Lists.Add((approver, approverEmployeeId));
            return Task.FromResult<IReadOnlyList<CorrectionListItem>>([]);
        }
    }

    private sealed class FakeExceptions : IAttendanceExceptionQuery, IAttendanceExceptionService
    {
        public List<(ExceptionFilter Filter, ExceptionViewer Viewer)> Calls { get; } = [];

        public List<(int ExceptionId, int AcceptedBy, bool AsHr, string? Reason)> Accepted { get; } = [];

        public Task<SaveResult> AcceptAsync(int exceptionId, int acceptedByEmployeeId, bool asHr, string? reason, CancellationToken cancellationToken)
        {
            Accepted.Add((exceptionId, acceptedByEmployeeId, asHr, reason));
            return Task.FromResult(SaveResult.Success(exceptionId));
        }

        public Task<IReadOnlyList<ExceptionListItem>> ListAsync(ExceptionFilter filter, ExceptionViewer viewer, CancellationToken cancellationToken)
        {
            Calls.Add((filter, viewer));
            return Task.FromResult<IReadOnlyList<ExceptionListItem>>([]);
        }
    }

    private sealed class FakeExceptionGroups : IAttendanceExceptionGroupQuery, IAttendanceExceptionGroupService
    {
        public List<(ExceptionGroupFilter Filter, ExceptionViewer Viewer)> Calls { get; } = [];

        public List<(int GroupId, int AcceptedBy, bool AsHr, string? Reason)> Accepted { get; } = [];

        public Task<PagedResult<ExceptionGroupListItem>> ListAsync(ExceptionGroupFilter filter, ExceptionViewer viewer, CancellationToken cancellationToken)
        {
            Calls.Add((filter, viewer));
            return Task.FromResult(new PagedResult<ExceptionGroupListItem>());
        }

        public Task SyncDayAsync(int employeeId, DateTime date, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<SaveResult> AcceptAsync(int groupId, int acceptedByEmployeeId, bool asHr, string? reason, CancellationToken cancellationToken)
        {
            Accepted.Add((groupId, acceptedByEmployeeId, asHr, reason));
            return Task.FromResult(SaveResult.Success(groupId));
        }
    }

    private sealed class FakeReviews : IAttendanceReviewService
    {
        public List<(int RecordId, int DecidedBy, bool Approved, bool AsHr, string? Reason)> Decisions { get; } = [];

        public List<(int ApproverId, bool IsHr)> Lists { get; } = [];

        public List<ReviewFilter> Filters { get; } = [];

        public Task<ReviewResult> DecideAsync(int recordId, int decidedByEmployeeId, bool asHr, bool approved, string? reason, CancellationToken cancellationToken)
        {
            Decisions.Add((recordId, decidedByEmployeeId, approved, asHr, reason));
            return Task.FromResult(ReviewResult.Success(1, approved ? AttendanceReviewOutcome.Approved : AttendanceReviewOutcome.Rejected, AttendanceRecordStatus.Approved));
        }

        public Task<PagedResult<ReviewListItem>> ListPendingAsync(int approverEmployeeId, bool isHr, ReviewFilter filter, CancellationToken cancellationToken)
        {
            Lists.Add((approverEmployeeId, isHr));
            Filters.Add(filter);
            return Task.FromResult(new PagedResult<ReviewListItem> { Page = filter.Page, PageSize = filter.PageSize });
        }
    }

    private sealed class FakeApprovals : IAttendanceApprovalService
    {
        public List<(int ApprovalId, int DecidedBy, bool Approved, bool AsHr, string? Reason)> Decisions { get; } = [];

        public List<(int ApproverId, bool IsManager, bool IsHr)> Lists { get; } = [];

        public List<ApprovalFilter> Filters { get; } = [];

        /// <summary>Gets or sets what the next decision answers; by default a review that was approved.</summary>
        public ApprovalResult? Next { get; set; }

        public Task<ApprovalResult> DecideAsync(int approvalId, int decidedByEmployeeId, bool asHr, bool approved, string? reason, CancellationToken cancellationToken)
        {
            Decisions.Add((approvalId, decidedByEmployeeId, approved, asHr, reason));
            return Task.FromResult(Next ?? ApprovalResult.Review(
                new AttendanceApproval { Id = approvalId, Type = AttendanceApprovalType.Review, Status = approved ? AttendanceApprovalStatus.Approved : AttendanceApprovalStatus.Rejected },
                approved ? AttendanceRecordStatus.Approved : AttendanceRecordStatus.Rejected));
        }

        public Task<PagedResult<ApprovalListItem>> ListPendingAsync(int approverEmployeeId, bool isManager, bool isHr, ApprovalFilter filter, CancellationToken cancellationToken)
        {
            Lists.Add((approverEmployeeId, isManager, isHr));
            Filters.Add(filter);
            return Task.FromResult(new PagedResult<ApprovalListItem> { Page = filter.Page, PageSize = filter.PageSize });
        }
    }

    private sealed class FakePayroll : IPayrollAttendanceExtract
    {
        public (DateTime From, DateTime To)? LastRange { get; private set; }

        public string? LastEmployee { get; private set; }

        public void Reset() => LastRange = null;

        public Task<IReadOnlyList<PayrollAttendanceDay>> GetApprovedRecordsAsync(DateTime payPeriodStart, DateTime payPeriodEnd, CancellationToken cancellationToken) =>
            GetApprovedRecordsAsync(payPeriodStart, payPeriodEnd, null, cancellationToken);

        public Task<IReadOnlyList<PayrollAttendanceDay>> GetApprovedRecordsAsync(DateTime payPeriodStart, DateTime payPeriodEnd, string? employee, CancellationToken cancellationToken)
        {
            LastRange = (payPeriodStart, payPeriodEnd);
            LastEmployee = employee;
            return Task.FromResult<IReadOnlyList<PayrollAttendanceDay>>([]);
        }

        public Task<IReadOnlyList<PayrollAttendanceDay>> GetApprovedRecordsAsync(DateTime payPeriodStart, DateTime payPeriodEnd, IReadOnlyCollection<int> employeeIds, bool includeClosedPeriods, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PayrollAttendanceDay>>([]);
    }

    private sealed class FakeHealth : IIntegrationHealthService
    {
        public Task<IntegrationHealthReport?> GetIntegrationHealthAsync(int integrationId, CancellationToken cancellationToken) =>
            Task.FromResult<IntegrationHealthReport?>(null);
    }

    private sealed class FakeAudit : IAttendanceAuditTrail
    {
        public void Record(string action, string entityType, int? entityId, string? details = null, string? actor = null)
        {
        }

        public void RecordNew(string action, Entity entity, string? details = null)
        {
        }

        public Task FlushNewAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<PagedResult<AuditLogEntry>> ListAsync(string? action, string? entityType, int? entityId, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<AuditLogEntry>());
    }
}
