using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;
using robeem.Web.Actors;
using robeem.Web.ApiClients;
using robeem.Web.Controllers;
using robeem.Web.Models;
using robeem.Web.Navigation;

namespace robeem.Tests.Web;

/// <summary>The attendance records screens (screens phase 5): the typed client and the controller.</summary>
public sealed class RecordsWebTests
{
    [Fact]
    public async Task TheRecordsClient_SendsOnlyTheFiltersThatWereGiven_AndUsesTheDayRoutes()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK, """{"items":[],"total":0,"page":1,"pageSize":25}""");
        var client = new RecordsApiClient(handler.CreateClient());

        await client.ListAsync(null, null, null, null, false, 1, 25, RecordSortField.Date, false, null, null, null, null, null, CancellationToken.None);
        await client.ListAsync(new DateTime(2026, 10, 1, 14, 30, 0), new DateTime(2026, 10, 31), 12, "PendingReview", true, 3, 50, RecordSortField.Worked, true, true, true, true, 2, 4, CancellationToken.None);

        var day = new StubHttpHandler(HttpStatusCode.OK, """{"employeeId":7,"employeeName":"Ada Lovelace","processed":true,"versions":[{"id":3,"version":2,"isCurrent":true,"workingHours":"08:00:00"}]}""");
        var detail = await new RecordsApiClient(day.CreateClient()).GetDayAsync(7, new DateTime(2026, 10, 5, 9, 0, 0), CancellationToken.None);

        Assert.Equal(
            ["/api/attendance/records?page=1&pageSize=25", "/api/attendance/records?page=3&pageSize=50&from=2026-10-01&to=2026-10-31&employeeId=12&status=PendingReview&onlyWithExceptions=true&sort=Worked&descending=true&underTime=true&inferred=true&overtime=true&minPunches=2&maxPunches=4"],
            handler.Requests.Select(r => r.RequestUri!.PathAndQuery));
        Assert.Equal("/api/attendance/records/7/2026-10-05", day.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal(TimeSpan.FromHours(8), Assert.Single(detail!.Versions).WorkingHours);
    }

    [Fact]
    public async Task TheRecordsClient_ReadsAPageWithItsTotal_AndTheEmployeeOptions()
    {
        var page = new StubHttpHandler(HttpStatusCode.OK, """{"items":[{"employeeId":7,"employeeName":"Ada Lovelace"}],"total":61,"page":2,"pageSize":25}""");
        var options = new StubHttpHandler(HttpStatusCode.OK, """[{"id":7,"name":"Ada Lovelace (E-1)"}]""");

        var result = await new RecordsApiClient(page.CreateClient()).ListAsync(null, null, null, null, false, 2, 25, RecordSortField.Date, false, null, null, null, null, null, CancellationToken.None);
        var employees = await new RecordsApiClient(options.CreateClient()).ListEmployeeOptionsAsync(CancellationToken.None);

        Assert.Equal((61, 2, 25, 3), (result.Total, result.Page, result.PageSize, result.PageCount));
        Assert.Equal(7, Assert.Single(result.Items).EmployeeId);
        Assert.Equal("/api/attendance/records/employee-options", options.Requests.Single().RequestUri!.PathAndQuery);
        Assert.Equal("Ada Lovelace (E-1)", Assert.Single(employees).Name);
    }

    [Fact]
    public async Task ADayAndAReprocess_MapA404ToNull_AndReprocessPostsToItsRoute()
    {
        var missing = new RecordsApiClient(new StubHttpHandler(HttpStatusCode.NotFound).CreateClient());
        var handler = new StubHttpHandler(HttpStatusCode.OK, """{"recordsWritten":2,"recordsUnchanged":0,"recordsRetired":1,"exceptionsRaised":0,"exceptionsResolved":1}""");

        var result = await new RecordsApiClient(handler.CreateClient()).ReprocessAsync(7, new DateTime(2026, 10, 5), CancellationToken.None);

        Assert.Null(await missing.GetDayAsync(9, new DateTime(2026, 10, 5), CancellationToken.None));
        Assert.Null(await missing.ReprocessAsync(9, new DateTime(2026, 10, 5), CancellationToken.None));
        Assert.Equal(("POST", "/api/attendance/records/7/2026-10-05/reprocess"), (handler.Requests.Single().Method.Method, handler.Requests.Single().RequestUri!.PathAndQuery));
        Assert.Equal((2, 1), (result!.RecordsWritten, result.RecordsRetired));
    }

    [Fact]
    public async Task TheList_TreatsAnUnknownStatusAsAny_AndPassesTheRest()
    {
        var records = new FakeRecords();
        var controller = Controller(records, ["Employee"]);

        var any = (RecordsIndexViewModel)((ViewResult)await controller.Index("Bogus", null, null, false, null, 0, 0, null, null, null, CancellationToken.None)).Model!;
        var askedForAny = records.Status;
        var pending = (RecordsIndexViewModel)((ViewResult)await controller.Index("PendingReview", new DateTime(2026, 10, 1), null, true, 12, 1, 25, null, null, null, CancellationToken.None)).Model!;

        Assert.Equal(("Any", null), (any.Status, askedForAny));
        Assert.Equal("PendingReview", pending.Status);
        Assert.Equal(("PendingReview", true, new DateTime(2026, 10, 1), 12), (records.Status, records.OnlyWithExceptions, records.From, records.EmployeeId));
        Assert.Equal(12, pending.EmployeeId);
    }

    [Fact]
    public async Task TheOpenExceptionsChoice_AsksTheApiForDaysWithAnOpenException_AndStaysChosenOnThePageLinks()
    {
        var records = new FakeRecords { Total = 61 };
        var controller = Controller(records, ["HRAdministrator"]);

        var model = (RecordsIndexViewModel)((ViewResult)await controller.Index(RecordsIndexViewModel.OpenExceptions, null, null, false, 4, 1, 20, null, null, null, CancellationToken.None)).Model!;

        // To the Api it is no status at all, only the days with an exception that is not closed.
        Assert.Equal((null, true), (records.Status, records.OnlyWithExceptions));
        Assert.Contains(RecordsIndexViewModel.OpenExceptions, RecordsIndexViewModel.Statuses);
        Assert.Equal(RecordsIndexViewModel.OpenExceptions, model.Status);
        Assert.Equal(RecordsIndexViewModel.OpenExceptions, model.Pager.RouteValues["status"]);
    }

    [Fact]
    public async Task ThePage_IsAskedFromTheServer_WithASizeFromTheOfferedOnes_AndShowsWhatTheServerAnswered()
    {
        var records = new FakeRecords { Total = 61, ServerPage = 2 };
        var controller = Controller(records, ["HRAdministrator"]);

        var model = (RecordsIndexViewModel)((ViewResult)await controller.Index(null, null, null, false, 12, 9, 7, null, null, null, CancellationToken.None)).Model!;

        // 7 is not a size on offer, and page 9 was past the end: the server's page is the one shown.
        Assert.Equal((9, RecordsIndexViewModel.DefaultPageSize), (records.PageAsked, records.PageSizeAsked));
        Assert.Equal((2, RecordsIndexViewModel.DefaultPageSize, 61, 12), (model.Page, model.PageSize, model.Total, model.EmployeeId));
        Assert.Equal("Ada Lovelace (E-1)", Assert.Single(model.Employees).Name);

        await controller.Index(null, null, null, false, null, -4, 100, null, null, null, CancellationToken.None);
        Assert.Equal((1, 100), (records.PageAsked, records.PageSizeAsked));
    }

    [Fact]
    public void ThePager_KeepsTheFilters_OnEveryPageLink_AndLinksOnlyTheNearbyPages()
    {
        var model = new RecordsIndexViewModel
        {
            Page = 6,
            PageSize = 10,
            Total = 200,
            Status = "Approved",
            From = new DateTime(2026, 10, 1),
            OnlyWithExceptions = true,
            EmployeeId = 12,
        };

        var pager = model.Pager;

        Assert.Equal((20, 51, 60), (pager.PageCount, pager.FirstItem, pager.LastItem));
        Assert.Equal([1, 4, 5, 6, 7, 8, 20], pager.Pages);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["pageSize"] = "10",
                ["status"] = "Approved",
                ["from"] = "2026-10-01",
                ["onlyWithExceptions"] = "true",
                ["employeeId"] = "12",
                ["page"] = "7",
            },
            pager.For(7));
    }

    [Theory]
    [InlineData(null, null, RecordSortField.Date, false)]
    [InlineData("worked", "desc", RecordSortField.Worked, true)]
    [InlineData("STATUS", "asc", RecordSortField.Status, false)]
    [InlineData("nonsense", "desc", RecordSortField.Date, true)]
    [InlineData("99", "sideways", RecordSortField.Date, false)]
    public async Task TheSort_IsOldestFirstByDefault_AndAnUnknownColumnFallsBackToTheDate(string? sort, string? dir, RecordSortField expected, bool descending)
    {
        var records = new FakeRecords();

        var model = (RecordsIndexViewModel)((ViewResult)await Controller(records, ["HRAdministrator"]).Index(null, null, null, false, null, 1, 20, sort, dir, null, CancellationToken.None)).Model!;

        Assert.Equal((expected, descending), (records.SortAsked, records.DescendingAsked));
        Assert.Equal((expected, descending), (model.Sort, model.Descending));
    }

    [Fact]
    public void TheEmployeesScreensLinkToAnEmployeesAttendance_OnlyForWhoMayOpenTheAttendanceScreen()
    {
        // The Employees list shows its Attendance link by the rule the menu and the access filter use.
        var attendance = NavigationMenu.Find("Records")!;

        Assert.Equal(NavAccess.Allowed, NavigationMenu.AccessTo(new FakeActor(["HRAdministrator"]), attendance));
        Assert.Equal(NavAccess.MissingRole, NavigationMenu.AccessTo(new FakeActor(["PayrollAdministrator"]), attendance));
        Assert.Equal(NavAccess.MissingRole, NavigationMenu.AccessTo(new FakeActor(["IntegrationAdministrator"]), attendance));
    }

    [Theory]
    [InlineData("UnderTimed", "Approved", true, null, null)]
    [InlineData("Approved", "Approved", false, null, null)]
    [InlineData("PendingReview", "PendingReview", null, null, null)]
    [InlineData("Inferred", null, null, true, null)]
    [InlineData("Overtime", null, null, null, true)]
    [InlineData("Any", null, null, null, null)]
    public async Task TheStatusFilter_AsksForUnderTimedInferredAndOvertimeDaysByTheirOwnFilters_AndApprovedLeavesTheUnderTimedOut(string chosen, string? status, bool? underTime, bool? inferred, bool? overtime)
    {
        var records = new FakeRecords();

        await Controller(records, ["HRAdministrator"]).Index(chosen, null, null, false, null, 1, 20, null, null, null, CancellationToken.None);

        Assert.Equal((status, underTime, inferred, overtime), (records.StatusAsked, records.UnderTimeAsked, records.InferredAsked, records.OvertimeAsked));
    }

    [Theory]
    [InlineData("0", null, 0)]
    [InlineData("gt0", 1, null)]
    [InlineData("gt1", 2, null)]
    [InlineData("gt4", 5, null)]
    [InlineData("gt5", null, null)]
    [InlineData(null, null, null)]
    [InlineData("nonsense", null, null)]
    public async Task ThePunchesFilter_AsksTheApiForTheNumberOfPunches_AndIgnoresAChoiceItDoesNotOffer(string? punches, int? min, int? max)
    {
        var records = new FakeRecords();

        var model = (RecordsIndexViewModel)((ViewResult)await Controller(records, ["HRAdministrator"]).Index(null, null, null, false, null, 1, 20, null, null, punches, CancellationToken.None)).Model!;

        Assert.Equal((min, max), (records.MinPunchesAsked, records.MaxPunchesAsked));
        Assert.Equal(min is null && max is null ? string.Empty : punches, model.Punches);
    }

    [Fact]
    public void ThePunchesFilter_IsKeptByEveryPageSortAndDayLink_AndOffersNoneAndMoreThanZeroToFour()
    {
        var model = new RecordsIndexViewModel { Page = 2, PageSize = 10, Total = 100, Punches = "gt2", Sort = RecordSortField.Overtime, Descending = true };

        Assert.Equal([string.Empty, "0", "gt0", "gt1", "gt2", "gt3", "gt4"], RecordsIndexViewModel.PunchChoices.Select(c => c.Value));
        Assert.Equal("gt2", model.Pager.RouteValues["punches"]);
        Assert.Equal("gt2", model.SortLink(RecordSortField.Worked)["punches"]);
        var link = model.DayLink(new RecordDayListItem { EmployeeId = 1, AttendanceDate = new DateTime(2026, 5, 20) }, 0);
        Assert.Equal("gt2", link["punches"]);
        Assert.False(new RecordsIndexViewModel().SortLink(RecordSortField.Worked).ContainsKey("punches"));
    }

    [Fact]
    public void TheStatusFilter_OffersOvertimeAndInferred_AndTheOpenExceptionsAndTheOtherChoicesToo()
    {
        Assert.Equal(["Any", "OpenExceptions", "PendingReview", "Approved", "UnderTimed", "Overtime", "Inferred", "Rejected"], RecordsIndexViewModel.Statuses);
        Assert.Equal("Inferred", DisplayFormats.Words(RecordsIndexViewModel.Inferred));
    }

    [Theory]
    [InlineData("Approved", 0, false, true, "Under timed", "primary")]
    [InlineData("Calculated", 0, false, true, "Under timed", "primary")]
    [InlineData("Approved", 0, false, false, "Approved", "success")]
    [InlineData("Approved", 1, false, true, "Approved", "success")]
    [InlineData("PendingReview", 0, false, true, "Pending review", "warning")]
    [InlineData("PendingReview", 2, false, true, "Open exceptions", "info")]
    [InlineData("Approved", 0, true, true, "Pending approval", "warning")]
    [InlineData("Rejected", 0, false, true, "Rejected", "danger")]
    public void ADayThatWorkedLessThanScheduled_IsUnderTimed_OnlyWhenNothingIsLeftToDecide(string status, int exceptions, bool pending, bool underTime, string label, string badge)
    {
        Assert.Equal((label, badge), (DisplayFormats.DayStatus(status, exceptions, pending, underTime), DisplayFormats.DayStatusBadge(status, exceptions, pending, underTime)));
    }

    [Fact]
    public void AColumnHeading_SortsAscendingFirst_ThenTurnsRound_KeepsTheFilters_AndStartsAtTheFirstPage()
    {
        var model = new RecordsIndexViewModel
        {
            Page = 4,
            PageSize = 50,
            Total = 400,
            EmployeeId = 2,
            Status = "Approved",
            Sort = RecordSortField.Worked,
            Descending = false,
        };

        var again = model.SortLink(RecordSortField.Worked);
        var other = model.SortLink(RecordSortField.Overtime);
        var date = new RecordsIndexViewModel().SortLink(RecordSortField.Date);

        Assert.Equal(("worked", "desc"), (again["sort"], again["dir"]));
        Assert.Equal(("overtime", "asc"), (other["sort"], other["dir"]));
        Assert.Equal("desc", date["dir"]);
        Assert.Equal(("2", "Approved", "50"), (other["employeeId"], other["status"], other["pageSize"]));
        Assert.DoesNotContain("page", other.Keys);
        Assert.Equal(("ascending", "none"), (model.AriaSort(RecordSortField.Worked), model.AriaSort(RecordSortField.Date)));

        // Every page link keeps the sort, and the default sort adds nothing to the address.
        Assert.Equal(("worked", "asc"), (model.Pager.For(5)["sort"], model.Pager.For(5)["dir"]));
        Assert.DoesNotContain("sort", new RecordsIndexViewModel().Pager.For(2).Keys);
    }

    [Fact]
    public async Task TheDay_OffersReprocessingToHrOnly_AndAnUnknownDayIsNotFound()
    {
        var records = new FakeRecords();

        var asHr = (RecordDayViewModel)((ViewResult)await Controller(records, ["HRAdministrator"]).Day(7, new DateTime(2026, 10, 5), CancellationToken.None)).Model!;
        var asEmployee = (RecordDayViewModel)((ViewResult)await Controller(records, ["Employee"]).Day(7, new DateTime(2026, 10, 5), CancellationToken.None)).Model!;
        records.Missing = true;

        Assert.Equal((true, false), (asHr.CanReprocess, asEmployee.CanReprocess));
        Assert.IsType<NotFoundResult>(await Controller(records, ["HRAdministrator"]).Day(9, new DateTime(2026, 10, 5), CancellationToken.None));
    }

    [Fact]
    public async Task TheDay_OffersTheNextDayOfTheListItWasOpenedFrom_EvenOnTheNextPage()
    {
        var records = new FakeRecords { WholeList = ListOfDays(5) };
        var controller = Controller(records, ["HRAdministrator"]);

        var second = (RecordDayViewModel)((ViewResult)await controller.Day(102, new DateTime(2026, 4, 3), CancellationToken.None, OpenedFrom(2))).Model!;
        var lastOfPage = (RecordDayViewModel)((ViewResult)await controller.Day(104, new DateTime(2026, 4, 5), CancellationToken.None, OpenedFrom(4))).Model!;
        var last = (RecordDayViewModel)((ViewResult)await controller.Day(105, new DateTime(2026, 4, 6), CancellationToken.None, OpenedFrom(5))).Model!;

        Assert.Equal((103, 3), (second.Next!.EmployeeId, second.NextPosition));
        Assert.Equal((105, 5), (lastOfPage.Next!.EmployeeId, lastOfPage.NextPosition));
        Assert.Null(last.Next);

        // The link carries the list on, with the next day's own place and the same filters.
        var link = second.NextLink();
        Assert.Equal(("103", "2026-04-04", "3", "OpenExceptions", "2"), (link["employeeId"], link["date"], link["position"], link["status"], link["pageSize"]));
    }

    [Fact]
    public async Task TheDay_WhenItHasLeftTheList_OffersTheDayThatMovedUpIntoItsPlace()
    {
        // Under a filter of open exceptions, a day whose exceptions were accepted is no longer listed: the day after it is now in its place.
        var records = new FakeRecords { WholeList = ListOfDays(5) };
        records.WholeList.RemoveAt(1);

        var model = (RecordDayViewModel)((ViewResult)await Controller(records, ["HRAdministrator"]).Day(102, new DateTime(2026, 4, 3), CancellationToken.None, OpenedFrom(2))).Model!;

        Assert.Equal((103, 2), (model.Next!.EmployeeId, model.NextPosition));
    }

    [Fact]
    public async Task TheDay_OpenedAnyOtherWay_HasNoNextDayAndDoesNotReadTheList()
    {
        var records = new FakeRecords { WholeList = ListOfDays(5) };
        var controller = Controller(records, ["HRAdministrator"]);

        var plain = (RecordDayViewModel)((ViewResult)await controller.Day(102, new DateTime(2026, 4, 3), CancellationToken.None)).Model!;
        var unplaced = (RecordDayViewModel)((ViewResult)await controller.Day(102, new DateTime(2026, 4, 3), CancellationToken.None, new RecordListContext { PageSize = 2 })).Model!;

        Assert.Null(plain.List);
        Assert.Null(plain.Next);
        Assert.Null(unplaced.List);
        Assert.Equal(0, records.ListCalls);
    }

    [Fact]
    public void TheListsLink_ToADay_CarriesTheFiltersAndThePlaceInTheList()
    {
        var model = new RecordsIndexViewModel
        {
            Status = RecordsIndexViewModel.OpenExceptions,
            EmployeeId = 7,
            From = new DateTime(2026, 4, 1),
            Sort = RecordSortField.Worked,
            Descending = true,
            Page = 3,
            PageSize = 10,
            OnlyWithExceptions = true,
        };

        var link = model.DayLink(new RecordDayListItem { EmployeeId = 50, AttendanceDate = new DateTime(2026, 4, 20) }, 1);
        var back = new RecordListContext { Status = "OpenExceptions", FilterEmployeeId = 7, PageSize = 10, Position = 22, Sort = "worked", Dir = "desc" }.ToIndexValues();

        // The day's own employee and the filter's employee are different values with different names.
        Assert.Equal(("50", "7", "2026-04-20", "22"), (link["employeeId"], link["filterEmployeeId"], link["date"], link["position"]));
        Assert.Equal(("OpenExceptions", "2026-04-01", "true", "worked", "desc", "10"), (link["status"], link["from"], link["onlyWithExceptions"], link["sort"], link["dir"], link["pageSize"]));

        // The way back is the page of the list the day was on.
        Assert.Equal(("3", "7", "OpenExceptions"), (back["page"], back["employeeId"], back["status"]));
    }

    [Fact]
    public async Task AnHrAdministratorCanLookForMissingDaysInTheFilteredPeriod_AndComesBackToTheSameList()
    {
        var records = new FakeRecords
        {
            CheckResult = new CheckMissingDaysResponse
            {
                From = new DateTime(2026, 4, 1),
                To = new DateTime(2026, 4, 30),
                DaysCalculated = 21,
                DaysDeferred = 3,
                DatesWithoutData = [new DateTime(2026, 4, 3)],
            },
        };
        var controller = Controller(records, ["HRAdministrator"]);

        var result = (RedirectToActionResult)await controller.CheckMissing(new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), 2, "Any", true, 50, CancellationToken.None);

        Assert.Equal(("Index", "2026-04-01", "2026-04-30", 2, "true", 50), (result.ActionName, result.RouteValues!["from"], result.RouteValues["to"], result.RouteValues["employeeId"], result.RouteValues["onlyWithExceptions"], result.RouteValues["pageSize"]));
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), 2), (records.CheckedFrom, records.CheckedTo, records.CheckedEmployee));
        var message = (string)controller.TempData["StatusMessage"]!;
        Assert.Contains("21 day(s) calculated", message);
        Assert.Contains("3 more are waiting", message);
        Assert.Contains("2026-04-03", message);
    }

    [Fact]
    public async Task AnHrAdministratorCanCalculateAgainFromADate_AndCarriesOnWhereTheRunStopped()
    {
        var records = new FakeRecords
        {
            ReprocessSinceResult = new ReprocessSinceResponse
            {
                From = new DateTime(2026, 4, 1),
                To = new DateTime(2026, 4, 30),
                DaysExamined = 20,
                DaysChanged = 4,
                RecordsWritten = 3,
                ExceptionsRaised = 2,
                ExceptionsResolved = 1,
                DaysInClosedPeriods = 5,
                NextFrom = new DateTime(2026, 4, 17),
            },
        };
        var controller = Controller(records, ["HRAdministrator"]);

        var result = (RedirectToActionResult)await controller.ReprocessSince(new DateTime(2026, 4, 1), 2, "Any", true, 50, CancellationToken.None);

        Assert.Equal((new DateTime(2026, 4, 1), 2), (records.ReprocessedFrom, records.ReprocessedEmployee));
        Assert.Equal(("Index", "2026-04-17", 2, "true", 50), (result.ActionName, result.RouteValues!["from"], result.RouteValues["employeeId"], result.RouteValues["onlyWithExceptions"], result.RouteValues["pageSize"]));
        var message = (string)controller.TempData["StatusMessage"]!;
        Assert.Contains("20 day(s) looked at, 4 changed", message);
        Assert.Contains("2 exception(s) raised, 1 closed", message);
        Assert.Contains("5 day(s) in closed pay periods were left alone", message);
        Assert.Contains("2026-04-17", message);
    }

    [Fact]
    public async Task CalculatingAgain_NeedsAFirstDay()
    {
        var records = new FakeRecords();
        var controller = Controller(records, ["HRAdministrator"]);

        await controller.ReprocessSince(null, null, null, false, 0, CancellationToken.None);

        Assert.Contains("first day", (string)controller.TempData["ErrorMessage"]!);
        Assert.Null(records.ReprocessedFrom);
    }

    [Fact]
    public async Task LookingForMissingDays_NeedsAFirstAndALastDay_InOrder_AndNotMoreThanAYear()
    {
        var records = new FakeRecords();
        var controller = Controller(records, ["HRAdministrator"]);

        await controller.CheckMissing(null, new DateTime(2026, 4, 30), null, null, false, 0, CancellationToken.None);
        Assert.Contains("first and the last day", (string)controller.TempData["ErrorMessage"]!);

        await controller.CheckMissing(new DateTime(2026, 4, 30), new DateTime(2026, 4, 1), null, null, false, 0, CancellationToken.None);
        Assert.Contains("can't be before the first", (string)controller.TempData["ErrorMessage"]!);

        await controller.CheckMissing(new DateTime(2025, 1, 1), new DateTime(2026, 4, 1), null, null, false, 0, CancellationToken.None);
        Assert.Contains("at most 366 days", (string)controller.TempData["ErrorMessage"]!);
        Assert.Null(records.CheckedFrom);
    }

    [Fact]
    public async Task LookingForMissingDays_WithNoDatesChosen_StartsAtTheStartDate_AndEndsAtTheLastDayEntered()
    {
        var records = new FakeRecords { CheckResult = new CheckMissingDaysResponse { From = new DateTime(2026, 4, 1), To = new DateTime(2026, 4, 30) } };
        var settings = new FakeSettings { Item = new AttendanceSettingsItem { StartDate = new DateTime(2026, 4, 1), LastAttendanceDate = new DateTime(2026, 4, 30) } };
        var controller = Controller(records, ["HRAdministrator"], settings: settings);

        var index = (RecordsIndexViewModel)((ViewResult)await controller.Index(null, null, null, false, null, 1, 20, null, null, null, CancellationToken.None)).Model!;
        await controller.CheckMissing(null, null, null, null, false, 0, CancellationToken.None);

        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2026, 4, 30)), (index.CheckFrom, index.CheckTo));
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2026, 4, 30)), (records.CheckedFrom, records.CheckedTo));
    }

    [Fact]
    public async Task OnlyHrIsOfferedTheButtonToLookForMissingDays()
    {
        var records = new FakeRecords();

        var asHr = (RecordsIndexViewModel)((ViewResult)await Controller(records, ["HRAdministrator"]).Index(null, null, null, false, null, 1, 20, null, null, null, CancellationToken.None)).Model!;
        var asManager = (RecordsIndexViewModel)((ViewResult)await Controller(records, ["Manager"]).Index(null, null, null, false, null, 1, 20, null, null, null, CancellationToken.None)).Model!;

        Assert.Equal((true, false), (asHr.CanCheckMissing, asManager.CanCheckMissing));
    }

    [Fact]
    public async Task Reprocessing_ReportsWhatChanged_AndReturnsToTheDay()
    {
        var records = new FakeRecords { Result = new ReprocessResponse { RecordsWritten = 1, RecordsRetired = 1 } };
        var controller = Controller(records, ["HRAdministrator"]);

        var changed = (RedirectToActionResult)await controller.Reprocess(7, new DateTime(2026, 10, 5), CancellationToken.None);
        var changedMessage = (string)controller.TempData["StatusMessage"]!;
        records.Result = new ReprocessResponse { RecordsUnchanged = 2 };
        await controller.Reprocess(7, new DateTime(2026, 10, 5), CancellationToken.None);

        Assert.Equal(("Day", 7, "2026-10-05"), (changed.ActionName, changed.RouteValues!["employeeId"], changed.RouteValues["date"]));
        Assert.Contains("1 record(s) written, 1 retired", changedMessage);
        Assert.Equal("The day was calculated again and nothing changed.", controller.TempData["StatusMessage"]);

        records.Missing = true;
        Assert.IsType<NotFoundResult>(await controller.Reprocess(9, new DateTime(2026, 10, 5), CancellationToken.None));
    }

    [Fact]
    public void TheAttendanceScreen_IsForManagersAndHr_NotForAnEmployeeWhoReadsTheirOwnUnderMe()
    {
        string[] Controllers(params string[] roles) => NavigationMenu.For(new FakeActor(roles)).SelectMany(s => s.Items).Select(i => i.Controller).ToArray();

        Assert.DoesNotContain("Records", Controllers("Employee"));
        Assert.Contains("MyAttendance", Controllers("Employee"));
        Assert.Contains("Records", Controllers("Manager"));
        Assert.Contains("Records", Controllers("HRAdministrator"));
        Assert.DoesNotContain("Records", Controllers("PayrollAdministrator", "IntegrationAdministrator"));
    }

    [Fact]
    public void AttendanceAndApprovals_ShareOneMenu_AndExceptionsIsATabOfAttendanceNotAnEntry()
    {
        var actor = new FakeActor(["Employee", "Manager", "HRAdministrator"]);

        var sections = NavigationMenu.For(actor);
        var section = Assert.Single(sections, s => s.Items.Any(i => i.Controller == "Records"));

        Assert.Contains(section.Items, i => i.Controller == "Approvals");
        Assert.DoesNotContain(sections.SelectMany(s => s.Items), i => i.Controller == "Exceptions");
        Assert.Equal("Records", NavigationMenu.Find("Exceptions")!.TabOf);
    }

    [Fact]
    public async Task TheEmployeePage_ShowsTheLast30Days_OfTheOnlyEmployeeTheUserMaySee_AndTotalsThem()
    {
        var records = new FakeRecords
        {
            Days =
            [
                new RecordDayListItem { EmployeeId = 12, TotalWorkingHours = TimeSpan.FromHours(8), TotalOvertimeHours = TimeSpan.FromHours(1), TotalBreakHours = TimeSpan.FromMinutes(30), ExceptionCount = 1 },
                new RecordDayListItem { EmployeeId = 12, TotalWorkingHours = TimeSpan.FromHours(7.5), TotalBreakHours = TimeSpan.FromMinutes(30) },
            ],
        };
        var exceptions = new FakeExceptions
        {
            Items = [new ExceptionListItem { Id = 2, Status = "Open" }, new ExceptionListItem { Id = 1, Status = "Closed" }],
        };

        var model = (EmployeeAttendanceViewModel)((ViewResult)await Controller(records, ["Employee"], exceptions).Employee(null, null, null, CancellationToken.None)).Model!;

        Assert.Equal(12, model.EmployeeId);
        Assert.Equal(DateTime.Today, model.To);
        Assert.Equal(DateTime.Today.AddDays(-29), model.From);
        Assert.Equal((12, 200, null), (records.EmployeeId, records.PageSizeAsked, records.Status));
        Assert.Equal(("All", 12), (exceptions.StatusAsked, exceptions.EmployeeAsked));
        Assert.Equal((TimeSpan.FromHours(15.5), TimeSpan.FromHours(1), TimeSpan.FromHours(1)), (model.TotalWorked, model.TotalOvertime, model.TotalBreak));
        Assert.Equal((1, 1), (model.DaysWithOpenExceptions, model.OpenExceptions));
        Assert.Equal([1, 2], model.Exceptions.Select(e => e.Id));
    }

    [Fact]
    public async Task TheEmployeePage_ReadsNothing_UntilAnEmployeeTheUserMaySeeIsChosen()
    {
        var records = new FakeRecords { Options = [new EmployeeOption { Id = 12, Name = "Ada" }, new EmployeeOption { Id = 13, Name = "Bob" }] };
        var exceptions = new FakeExceptions();
        var controller = Controller(records, ["HRAdministrator"], exceptions);

        var none = (EmployeeAttendanceViewModel)((ViewResult)await controller.Employee(null, null, null, CancellationToken.None)).Model!;
        var stranger = (EmployeeAttendanceViewModel)((ViewResult)await controller.Employee(99, null, null, CancellationToken.None)).Model!;

        Assert.Equal((null, null), (none.EmployeeId, stranger.EmployeeId));
        Assert.Equal((0, 0), (records.ListCalls, exceptions.ListCalls));
    }

    [Fact]
    public async Task TheEmployeePage_CutsARangeLongerThan92Days_AndPutsTheDatesInOrder()
    {
        var records = new FakeRecords { Options = [new EmployeeOption { Id = 12, Name = "Ada" }, new EmployeeOption { Id = 13, Name = "Bob" }] };
        var controller = Controller(records, ["HRAdministrator"]);

        var cut = (EmployeeAttendanceViewModel)((ViewResult)await controller.Employee(12, new DateTime(2026, 1, 1), new DateTime(2026, 10, 31), CancellationToken.None)).Model!;
        var swapped = (EmployeeAttendanceViewModel)((ViewResult)await controller.Employee(12, new DateTime(2026, 10, 31), new DateTime(2026, 10, 1), CancellationToken.None)).Model!;

        Assert.Equal((true, new DateTime(2026, 10, 31), new DateTime(2026, 10, 31).AddDays(-91)), (cut.RangeShortened, cut.To, cut.From));
        Assert.Equal((false, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31)), (swapped.RangeShortened, swapped.From, swapped.To));
    }

    [Fact]
    public async Task MyAttendance_ShowsTheSignedInEmployeesOwnDays_NotWhoeverTheApiOffers()
    {
        // The actor is employee 1; the Api also offers 12 (an HR user is offered everyone), who must not be shown.
        var records = new FakeRecords { Days = [new RecordDayListItem { EmployeeId = 1, AttendanceDate = new DateTime(2026, 8, 17), TotalWorkingHours = TimeSpan.FromHours(8) }] };
        var exceptions = new FakeExceptions { Items = [new ExceptionListItem { Id = 5, Status = "Open" }] };
        var controller = new MyAttendanceController(records, exceptions, new FakeActor(["Employee"]));

        var model = (EmployeeAttendanceViewModel)((ViewResult)await controller.Index(null, null, CancellationToken.None)).Model!;

        Assert.Equal(1, model.EmployeeId);
        Assert.Equal((1, 200, null), (records.EmployeeId, records.PageSizeAsked, records.Status));
        Assert.Equal(("All", 1), (exceptions.StatusAsked, exceptions.EmployeeAsked));
        Assert.Equal((1, 1, TimeSpan.FromHours(8)), (model.Days.Count, model.OpenExceptions, model.TotalWorked));
    }

    [Fact]
    public async Task MyAttendance_StartsOnTheLatestMonthThatHasADay_Whole()
    {
        var records = new FakeRecords { Days = [new RecordDayListItem { EmployeeId = 1, AttendanceDate = new DateTime(2026, 2, 11) }] };
        var controller = new MyAttendanceController(records, new FakeExceptions(), new FakeActor(["Employee"]));

        var model = (EmployeeAttendanceViewModel)((ViewResult)await controller.Index(null, null, CancellationToken.None)).Model!;

        Assert.Equal((new DateTime(2026, 2, 1), new DateTime(2026, 2, 28), false), (model.From, model.To, model.RangeShortened));
        Assert.Equal(2, records.ListCalls);
    }

    [Fact]
    public async Task MyAttendance_StartsOnTheLast30Days_WhenNoDayWasCalculatedYet_AndDatesAskedForAreKept()
    {
        var none = new MyAttendanceController(new FakeRecords(), new FakeExceptions(), new FakeActor(["Employee"]));
        var model = (EmployeeAttendanceViewModel)((ViewResult)await none.Index(null, null, CancellationToken.None)).Model!;
        Assert.Equal((DateTime.Today.AddDays(-29), DateTime.Today), (model.From, model.To));

        var records = new FakeRecords { Days = [new RecordDayListItem { EmployeeId = 1, AttendanceDate = new DateTime(2026, 8, 17) }] };
        var asked = (EmployeeAttendanceViewModel)((ViewResult)await new MyAttendanceController(records, new FakeExceptions(), new FakeActor(["Employee"]))
            .Index(new DateTime(2026, 5, 1), new DateTime(2026, 5, 31), CancellationToken.None)).Model!;

        Assert.Equal((new DateTime(2026, 5, 1), new DateTime(2026, 5, 31)), (asked.From, asked.To));
        Assert.Equal(1, records.ListCalls);
    }

    [Fact]
    public async Task MyAttendance_CutsALongRange_LikeTheEmployeePage()
    {
        var controller = new MyAttendanceController(new FakeRecords(), new FakeExceptions(), new FakeActor(["Employee"]));

        var model = (EmployeeAttendanceViewModel)((ViewResult)await controller.Index(new DateTime(2026, 1, 1), new DateTime(2026, 10, 31), CancellationToken.None)).Model!;

        Assert.Equal((true, new DateTime(2026, 10, 31).AddDays(-91)), (model.RangeShortened, model.From));
    }

    [Fact]
    public void TheMeSection_IsForTheEmployeeRoleOnly_AndHoldsTheThreeReadOnlyScreens()
    {
        string[] Screens(params string[] roles) =>
            NavigationMenu.For(new FakeActor(roles)).SelectMany(s => s.Items).Select(i => i.Controller).ToArray();

        Assert.Equal(["MyAttendance", "MyLeaves", "HolidayCalendar"], NavigationMenu.For(new FakeActor(["Employee"])).Single(s => s.Title == "Me").Items.Select(i => i.Controller));
        Assert.DoesNotContain("MyAttendance", Screens("Manager"));
        Assert.DoesNotContain("MyLeaves", Screens("HRAdministrator"));
        Assert.DoesNotContain("HolidayCalendar", Screens("Manager", "HRAdministrator"));
    }

    [Fact]
    public void ADaysRow_IsShadedBySequence_AndGetsALineWhereTheSameEmployeesNextSequenceBegins()
    {
        var sunday = new RecordDayListItem { EmployeeId = 1, SequenceNumber = 100 };
        var monday = new RecordDayListItem { EmployeeId = 1, SequenceNumber = 101 };
        var tuesday = new RecordDayListItem { EmployeeId = 1, SequenceNumber = 101 };
        var other = new RecordDayListItem { EmployeeId = 2, SequenceNumber = 100 };

        Assert.Equal("seq-even", DisplayFormats.SequenceRow(sunday, null));
        Assert.Equal("seq-odd seq-start", DisplayFormats.SequenceRow(monday, sunday));
        Assert.Equal("seq-odd", DisplayFormats.SequenceRow(tuesday, monday));

        // Another employee's row is not the end of this one's sequence, so no line, only the shade.
        Assert.Equal("seq-even", DisplayFormats.SequenceRow(other, tuesday));
    }

    [Fact]
    public void AnEmployee_HasNoAttendanceOrMyWorkMenu_ButAManagerAndHrKeepThem()
    {
        List<NavSection> Sections(params string[] roles) => NavigationMenu.For(new FakeActor(roles)).ToList();

        var employee = Sections("Employee");
        Assert.DoesNotContain(employee, s => s.Title == "My work");
        Assert.DoesNotContain(employee.SelectMany(s => s.Items), i => i.Controller is "Records" or "Approvals");

        var manager = Sections("Employee", "Manager");
        Assert.Equal(["Records", "LeaveRequests", "Approvals"], manager.Single(s => s.Title == "My work").Items.Select(i => i.Controller));

        var hr = Sections("HRAdministrator");
        Assert.Equal(["Records", "LeaveRequests", "Approvals"], hr.Single(s => s.Title == "My work").Items.Select(i => i.Controller));
        Assert.DoesNotContain(employee.SelectMany(s => s.Items), i => i.Controller == "LeaveRequests");
    }

    private static List<RecordDayListItem> ListOfDays(int count) =>
        Enumerable.Range(1, count).Select(i => new RecordDayListItem { EmployeeId = 100 + i, AttendanceDate = new DateTime(2026, 4, 1).AddDays(i), EmployeeName = $"Employee {i}" }).ToList();

    private static RecordListContext OpenedFrom(int position, int pageSize = 2) =>
        new() { Status = RecordsIndexViewModel.OpenExceptions, PageSize = pageSize, Position = position };

    private static RecordsController Controller(FakeRecords records, string[] roles, FakeExceptions? exceptions = null, FakeSettings? settings = null) =>
        new(records, exceptions ?? new FakeExceptions(), new FakeActor(roles), settings ?? new FakeSettings()) { TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider()) };

    private sealed class FakeSettings : IAttendanceSettingsApiClient
    {
        public AttendanceSettingsItem Item { get; init; } = new();

        public Task<AttendanceSettingsItem> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Item);

        public Task<ApiSaveResult> SaveAsync(AttendanceSettingsInput input, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private sealed class FakeActor : ICurrentActor
    {
        private readonly string[] _roles;

        public FakeActor(string[] roles)
        {
            _roles = roles;
        }

        public bool HasChoice => true;

        public ActingAs? Choice => new(1, "Test", _roles);

        public bool IsInRole(string role) => _roles.Contains(role);

        public bool IsInAnyRole(params string[] roles) => roles.Any(IsInRole);
    }

    private sealed class FakeRecords : IRecordsApiClient
    {
        public string? Status { get; private set; }

        public bool OnlyWithExceptions { get; private set; }

        public DateTime? From { get; private set; }

        public int? EmployeeId { get; private set; }

        public bool Missing { get; set; }

        public ReprocessResponse Result { get; set; } = new();

        public CheckMissingDaysResponse CheckResult { get; set; } = new();

        public DateTime? CheckedFrom { get; private set; }

        public DateTime? CheckedTo { get; private set; }

        public int? CheckedEmployee { get; private set; }

        public ReprocessSinceResponse ReprocessSinceResult { get; set; } = new();

        public DateTime? ReprocessedFrom { get; private set; }

        public int? ReprocessedEmployee { get; private set; }

        public int PageAsked { get; private set; }

        public int PageSizeAsked { get; private set; }

        public RecordSortField SortAsked { get; private set; }

        public bool DescendingAsked { get; private set; }

        public bool? UnderTimeAsked { get; private set; }

        public bool? InferredAsked { get; private set; }

        public bool? OvertimeAsked { get; private set; }

        public int? MinPunchesAsked { get; private set; }

        public int? MaxPunchesAsked { get; private set; }

        public string? StatusAsked { get; private set; }

        public int Total { get; set; }

        public IReadOnlyList<RecordDayListItem> Days { get; set; } = Array.Empty<RecordDayListItem>();

        public IReadOnlyList<EmployeeOption> Options { get; set; } = [new EmployeeOption { Id = 12, Name = "Ada Lovelace (E-1)" }];

        public int ListCalls { get; private set; }

        public int ServerPage { get; set; } = 1;

        /// <summary>Gets or sets every day of the list, served page by page; when null, <see cref="Days"/> answers every page.</summary>
        public List<RecordDayListItem>? WholeList { get; set; }

        public Task<PagedResult<RecordDayListItem>> ListAsync(DateTime? from, DateTime? to, int? employeeId, string? status, bool onlyWithExceptions, int page, int pageSize, RecordSortField sort, bool descending, bool? underTime, bool? inferred, bool? overtime, int? minPunches, int? maxPunches, CancellationToken cancellationToken)
        {
            (SortAsked, DescendingAsked, UnderTimeAsked, StatusAsked, InferredAsked, OvertimeAsked) = (sort, descending, underTime, status, inferred, overtime);
            (MinPunchesAsked, MaxPunchesAsked) = (minPunches, maxPunches);
            (From, Status, OnlyWithExceptions, EmployeeId) = (from, status, onlyWithExceptions, employeeId);
            (PageAsked, PageSizeAsked) = (page, pageSize);
            ListCalls++;
            if (WholeList is { } whole)
            {
                // Pages the way the Api does: a page past the end is answered with the last one.
                var last = Math.Max(1, (int)Math.Ceiling(whole.Count / (double)pageSize));
                var shown = Math.Min(page, last);
                return Task.FromResult(new PagedResult<RecordDayListItem> { Items = whole.Skip((shown - 1) * pageSize).Take(pageSize).ToList(), Total = whole.Count, Page = shown, PageSize = pageSize });
            }

            return Task.FromResult(new PagedResult<RecordDayListItem> { Items = Days, Total = Total, Page = ServerPage, PageSize = pageSize });
        }

        public Task<IReadOnlyList<EmployeeOption>> ListEmployeeOptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Options);

        public Task<RecordDayDetail?> GetDayAsync(int employeeId, DateTime date, CancellationToken cancellationToken) =>
            Task.FromResult<RecordDayDetail?>(Missing ? null : new RecordDayDetail { EmployeeId = employeeId, AttendanceDate = date });

        public Task<ReprocessResponse?> ReprocessAsync(int employeeId, DateTime date, CancellationToken cancellationToken) =>
            Task.FromResult<ReprocessResponse?>(Missing ? null : Result);

        public Task<CheckMissingDaysResponse> CheckMissingDaysAsync(DateTime from, DateTime to, int? employeeId, CancellationToken cancellationToken)
        {
            (CheckedFrom, CheckedTo, CheckedEmployee) = (from, to, employeeId);
            return Task.FromResult(CheckResult);
        }

        public Task<ReprocessSinceResponse> ReprocessSinceAsync(DateTime from, int? employeeId, CancellationToken cancellationToken)
        {
            (ReprocessedFrom, ReprocessedEmployee) = (from, employeeId);
            return Task.FromResult(ReprocessSinceResult);
        }
    }

    private sealed class FakeExceptions : IExceptionsApiClient
    {
        public IReadOnlyList<ExceptionListItem> Items { get; set; } = Array.Empty<ExceptionListItem>();

        public string? StatusAsked { get; private set; }

        public int? EmployeeAsked { get; private set; }

        public int ListCalls { get; private set; }

        public Task<IReadOnlyList<ExceptionListItem>> ListAsync(string? status, DateTime? from, DateTime? to, int? employeeId, int take, CancellationToken cancellationToken)
        {
            (StatusAsked, EmployeeAsked) = (status, employeeId);
            ListCalls++;
            return Task.FromResult(Items);
        }

        public Task<PagedResult<ExceptionGroupListItem>> ListGroupsAsync(string? status, DateTime? from, DateTime? to, int? employeeId, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiSaveResult> AcceptGroupAsync(int groupId, AcceptExceptionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<EmployeeOption>> ListEmployeeOptionsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiSaveResult> AcceptAsync(int exceptionId, AcceptExceptionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
