using System.Globalization;
using Microsoft.EntityFrameworkCore;
using robeem.Application.Common;
using robeem.Application.HR.Absence;
using robeem.Application.HR.Leaves;
using robeem.Application.Persistence;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class PayrollCompensationService : IPayrollCompensationService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;
    private const int NoteMaxLength = 500;

    private readonly IRobeemDbContext _db;
    private readonly IPayrollAttendanceExtract _extract;
    private readonly IAttendancePolicyResolver _policies;
    private readonly IEmployeeAbsenceCalendar _absences;
    private readonly ILeaveService _leaves;
    private readonly IPayPeriodService _periods;
    private readonly IAttendanceAuditTrail _audit;
    private readonly TimeProvider _clock;
    private readonly IScheduleResolutionService _schedules;

    public PayrollCompensationService(
        IRobeemDbContext db,
        IPayrollAttendanceExtract extract,
        IAttendancePolicyResolver policies,
        IEmployeeAbsenceCalendar absences,
        ILeaveService leaves,
        IPayPeriodService periods,
        IAttendanceAuditTrail audit,
        TimeProvider clock,
        IScheduleResolutionService schedules)
    {
        _db = db;
        _schedules = schedules;
        _extract = extract;
        _policies = policies;
        _absences = absences;
        _leaves = leaves;
        _periods = periods;
        _audit = audit;
        _clock = clock;
    }

    public async Task<PagedResult<CompensationOverviewItem>> ListAsync(string? search, string? mode, DateTime? date, int page, int pageSize, CancellationToken cancellationToken)
    {
        var (reports, total, current, size) = await PageOfReportsAsync(search, mode, date, page, pageSize, cancellationToken);
        return new PagedResult<CompensationOverviewItem>
        {
            Items = reports.Select(ToOverview).ToList(),
            Total = total,
            Page = current,
            PageSize = size,
        };
    }

    public async Task<IReadOnlyList<CompensationDayRow>> ListDaysAsync(string? search, string? mode, DateTime? date, CancellationToken cancellationToken)
    {
        var all = new List<CompensationDayRow>();
        var seen = 0;
        for (var page = 1; ; page++)
        {
            var (reports, total, _, _) = await PageOfReportsAsync(search, mode, date, page, MaxPageSize, cancellationToken);
            foreach (var report in reports)
            {
                all.AddRange(report.Days.Select(day => new CompensationDayRow
                {
                    EmployeeId = report.EmployeeId,
                    EmployeeNumber = report.EmployeeNumber,
                    EmployeeName = report.EmployeeName,
                    ScheduleName = report.ScheduleName,
                    PeriodStart = report.PeriodStart,
                    PeriodEnd = report.PeriodEnd,
                    PeriodIsClosed = report.IsClosed,
                    Day = day,
                }));
            }

            seen += reports.Count;
            if (seen >= total || reports.Count == 0)
            {
                return all;
            }
        }
    }

    public async Task<IReadOnlyList<CompensationOverviewItem>> ListAllAsync(string? search, string? mode, DateTime? date, CancellationToken cancellationToken)
    {
        var all = new List<CompensationOverviewItem>();
        for (var page = 1; ; page++)
        {
            var result = await ListAsync(search, mode, date, page, MaxPageSize, cancellationToken);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0)
            {
                return all;
            }
        }
    }

    public async Task<CompensationReport?> GetReportAsync(int employeeId, string? mode, DateTime? date, CancellationToken cancellationToken)
    {
        var who = await _db.Profiles.AsNoTracking()
            .Where(p => p.Id == employeeId)
            .Select(p => new Who(p.Id, p.EmployeeNumber, p.FirstName + " " + p.LastName, p.PayBasis == PayBasis.Hourly))
            .SingleOrDefaultAsync(cancellationToken);
        return who is null ? null : (await ReportsAsync([who], mode, date, cancellationToken))[employeeId];
    }

    public async Task<SaveResult> DecideAsync(CompensationDecisionRequest request, int decidedById, CancellationToken cancellationToken)
    {
        var report = await GetReportAsync(request.EmployeeId, IPayrollCompensationService.ContainingPeriod, request.PeriodStart, cancellationToken);
        if (report is null)
        {
            return SaveResult.Missing();
        }

        if (report.PeriodStart.Date != request.PeriodStart.Date)
        {
            return SaveResult.Invalid(nameof(CompensationDecisionRequest.PeriodStart), $"That is not the first day of the employee's pay period: it starts on {report.PeriodStart:yyyy-MM-dd}.");
        }

        if (report.IsClosed)
        {
            return SaveResult.Invalid(nameof(CompensationDecisionRequest.PeriodStart), "The pay period is closed: its decisions are locked.");
        }

        if (!await _db.Profiles.AnyAsync(p => p.Id == decidedById, cancellationToken))
        {
            return SaveResult.Invalid(nameof(CompensationDecisionRequest.EmployeeId), "The user who decides does not exist.");
        }

        var errors = new Dictionary<string, string>();
        var chosen = new HashSet<(DateTime, string)>();
        var wanted = Validate(report, request.Lines, chosen, errors);

        // One decision for every under time line that has none yet.
        if (request.UndecidedUndertime is { } bulk)
        {
            if (!Enum.TryParse<CompensationDecisionKind>(bulk, out var bulkDecision) || !CompensationCalculator.UndertimeChoices.Contains(bulkDecision))
            {
                errors[nameof(CompensationDecisionRequest.UndecidedUndertime)] = "Decide the under time lines that have no decision with Ignore or Penalise. Leave adds leaves, so it is decided line by line.";
            }
            else
            {
                // A day with no punch has leave to choose from, never a bulk decision.
                foreach (var line in report.Lines.Where(l => l is { LineKind: CompensationLine.Undertime, NeedsDecision: true, IsCoveredByLeave: false, IsAbsent: false }))
                {
                    if (chosen.Add((line.Date.Date, line.LineKind)))
                    {
                        wanted.Add(new Wanted(line, bulkDecision, nameof(LeaveType.Annual), null, nameof(CompensationDecisionRequest.UndecidedUndertime), bulkDecision.ToString()));
                    }
                }
            }
        }

        if (errors.Count == 0 && wanted.Count == 0 && request.Lines.Count == 0)
        {
            errors[nameof(CompensationDecisionRequest.Lines)] = "Choose at least one line to decide.";
        }

        if (errors.Count > 0)
        {
            return SaveResult.Invalid(errors);
        }

        // A line whose decision is the one already in force is not decided again (its draft, if any, is still finished).
        var finished = wanted.Select(w => (w.Line.Date.Date, w.Line.LineKind)).ToHashSet();
        wanted.RemoveAll(w => !w.Line.NeedsDecision && w.Line.Decision == w.Choice);

        var needsDays = wanted.Any(w => w.Decision is CompensationDecisionKind.PaidLeave or CompensationDecisionKind.UnpaidLeave && !w.Line.IsAbsent);
        var days = needsDays
            ? (await _extract.GetApprovedRecordsAsync(report.PeriodStart, report.PeriodEnd, [request.EmployeeId], false, cancellationToken)).ToDictionary(d => d.AttendanceDate.Date)
            : new Dictionary<DateTime, PayrollAttendanceDay>();

        var now = _clock.GetLocalNow().DateTime;
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var item in wanted)
            {
                var minutes = item.Line.Minutes;
                var leaveIds = new List<int>();
                if (item.Decision is CompensationDecisionKind.PaidLeave or CompensationDecisionKind.UnpaidLeave)
                {
                    // A day with no punch is covered by a leave of the whole day (which also settles its no-show); other under time by part-day
                    // leaves over the time missed at the start and end of the shifts.
                    var windows = item.Line.IsAbsent
                        ? [(item.Line.Date.Date, item.Line.Date.Date.AddMinutes(item.Line.Minutes))]
                        : CompensationCalculator.MissedWindows(days[item.Line.Date.Date]);
                    foreach (var (start, end) in windows)
                    {
                        var created = await _leaves.CreateAsync(
                            new LeaveInput
                            {
                                EmployeeId = request.EmployeeId,
                                LeaveType = item.LeaveType,
                                StartDate = start.Date,
                                EndDate = start.Date,
                                IsPartDay = !item.Line.IsAbsent,
                                StartTime = start.ToString("HH:mm", CultureInfo.InvariantCulture),
                                EndTime = end.ToString("HH:mm", CultureInfo.InvariantCulture),
                                Notes = item.Line.IsAbsent
                                    ? $"No punch on {item.Line.Date:yyyy-MM-dd}, decided in the compensation report."
                                    : $"Under time of {item.Line.Date:yyyy-MM-dd}, decided in the compensation report.",
                            },
                            cancellationToken);
                        if (!created.Succeeded)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            _db.ChangeTracker.Clear();
                            return SaveResult.Invalid(item.Key, created.Errors.Count > 0 ? string.Join(" ", created.Errors.Values) : "The leave could not be added.");
                        }

                        leaveIds.Add(created.Id!.Value);
                    }

                    // What the leave covers is the time it was placed on, never more than the under time of the day.
                    minutes = Math.Min(item.Line.Minutes, windows.Sum(w => (int)(w.End - w.Start).TotalMinutes));
                }

                _db.PayCompensationDecisions.Add(new PayCompensationDecision
                {
                    EmployeeId = request.EmployeeId,
                    AttendanceDate = DateTime.SpecifyKind(item.Line.Date.Date, DateTimeKind.Unspecified),
                    LineKind = Enum.Parse<CompensationLineKind>(item.Line.LineKind),
                    Decision = item.Decision,
                    Minutes = minutes,
                    LeaveIds = string.Join(",", leaveIds),
                    LeaveType = item.Decision is CompensationDecisionKind.PaidLeave or CompensationDecisionKind.UnpaidLeave ? item.LeaveType : null,
                    DecidedById = decidedById,
                    DecidedAt = now,
                    Note = item.Note,
                });
                var details = $"Employee {request.EmployeeId}, {item.Line.Date:yyyy-MM-dd}, {item.Line.LineKind}: {item.Decision} ({minutes} min)"
                    + (leaveIds.Count > 0 ? $", leave {string.Join(", ", leaveIds)} added to the employee's leaves" : string.Empty)
                    + (item.Note is null ? "." : $". {item.Note}");
                _audit.Record(AttendanceAuditActions.CompensationDecided, nameof(PayCompensationDecision), null, details);
            }

            // The lines are decided: their drafts are finished.
            var drafts = await _db.PayCompensationDrafts
                .Where(d => d.EmployeeId == request.EmployeeId && d.AttendanceDate >= report.PeriodStart && d.AttendanceDate <= report.PeriodEnd)
                .ToListAsync(cancellationToken);
            _db.PayCompensationDrafts.RemoveRange(drafts.Where(d => finished.Contains((d.AttendanceDate.Date, d.LineKind.ToString()))));

            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            _db.ChangeTracker.Clear();
            throw;
        }

        return SaveResult.Success(wanted.Count);
    }

    public async Task<SaveResult> SaveDraftAsync(CompensationDraftRequest request, int savedById, CancellationToken cancellationToken)
    {
        var report = await GetReportAsync(request.EmployeeId, IPayrollCompensationService.ContainingPeriod, request.PeriodStart, cancellationToken);
        if (report is null)
        {
            return SaveResult.Missing();
        }

        if (report.PeriodStart.Date != request.PeriodStart.Date)
        {
            return SaveResult.Invalid(nameof(CompensationDraftRequest.PeriodStart), $"That is not the first day of the employee's pay period: it starts on {report.PeriodStart:yyyy-MM-dd}.");
        }

        if (report.IsClosed)
        {
            return SaveResult.Invalid(nameof(CompensationDraftRequest.PeriodStart), "The pay period is closed: its decisions are locked.");
        }

        if (!await _db.Profiles.AnyAsync(p => p.Id == savedById, cancellationToken))
        {
            return SaveResult.Invalid(nameof(CompensationDraftRequest.EmployeeId), "The user who saves the draft does not exist.");
        }

        var errors = new Dictionary<string, string>();
        var wanted = Validate(report, request.Lines, [], errors);
        if (errors.Count > 0)
        {
            return SaveResult.Invalid(errors);
        }

        // The draft is the whole form as it was left: it replaces the period's earlier one.
        var now = _clock.GetLocalNow().DateTime;
        var earlier = await _db.PayCompensationDrafts
            .Where(d => d.EmployeeId == request.EmployeeId && d.AttendanceDate >= report.PeriodStart && d.AttendanceDate <= report.PeriodEnd)
            .ToListAsync(cancellationToken);
        _db.PayCompensationDrafts.RemoveRange(earlier);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var item in wanted)
        {
            _db.PayCompensationDrafts.Add(new PayCompensationDraft
            {
                EmployeeId = request.EmployeeId,
                AttendanceDate = DateTime.SpecifyKind(item.Line.Date.Date, DateTimeKind.Unspecified),
                LineKind = Enum.Parse<CompensationLineKind>(item.Line.LineKind),
                Choice = item.Choice,
                Note = item.Note,
                SavedById = savedById,
                SavedAt = now,
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(wanted.Count);
    }

    public async Task<SaveResult> ClosePeriodAsync(CompensationCloseRequest request, CancellationToken cancellationToken)
    {
        var report = await GetReportAsync(request.EmployeeId, IPayrollCompensationService.ContainingPeriod, request.PeriodStart, cancellationToken);
        if (report is null)
        {
            return SaveResult.Missing();
        }

        if (report.PeriodStart.Date != request.PeriodStart.Date)
        {
            return SaveResult.Invalid(nameof(CompensationCloseRequest.PeriodStart), $"That is not the first day of the employee's pay period: it starts on {report.PeriodStart:yyyy-MM-dd}.");
        }

        if (report.IsClosed)
        {
            return SaveResult.Invalid(nameof(CompensationCloseRequest.PeriodStart), "The pay period is already closed.");
        }

        return report.CannotCloseReason is { } reason
            ? SaveResult.Invalid(nameof(CompensationCloseRequest.PeriodStart), reason)
            : await _periods.CloseForEmployeeAsync(request.EmployeeId, report.PeriodStart, report.PeriodEnd, cancellationToken);
    }

    public async Task<CompensationCloseAllResult> CloseAllAsync(string? search, string? mode, DateTime? date, CancellationToken cancellationToken)
    {
        int closed = 0, already = 0, nothing = 0, notEnded = 0, notReady = 0, refused = 0;
        var skipped = new List<CompensationSkippedEmployee>();
        void Skip(CompensationOverviewItem item, string reason)
        {
            if (skipped.Count < CompensationCloseAllResult.MaxSkippedListed)
            {
                skipped.Add(new CompensationSkippedEmployee { EmployeeId = item.EmployeeId, EmployeeNumber = item.EmployeeNumber, EmployeeName = item.EmployeeName, Reason = reason });
            }
        }

        for (var page = 1; ; page++)
        {
            // The same pages as the overview, so what is closed is what was on the screen. Closing does not change who is on which page.
            var result = await ListAsync(search, mode, date, page, MaxPageSize, cancellationToken);
            foreach (var item in result.Items)
            {
                if (item.IsClosed)
                {
                    already++;
                }
                else if (!item.PeriodHasEnded)
                {
                    notEnded++;
                    Skip(item, $"its period ends on {item.PeriodEnd:yyyy-MM-dd}");
                }
                else if (item.NotReadyDays > 0)
                {
                    notReady++;
                    Skip(item, $"{item.NotReadyDays} day(s) are not ready for payroll");
                }
                else if (item.Summary.PaidDays == 0)
                {
                    nothing++;
                }
                else if ((await _periods.CloseForEmployeeAsync(item.EmployeeId, item.PeriodStart, item.PeriodEnd, cancellationToken)) is { Succeeded: true })
                {
                    closed++;
                }
                else
                {
                    refused++;
                    Skip(item, "the pay period could not be closed (it may overlap another period of the employee)");
                }
            }

            if (page * MaxPageSize >= result.Total || result.Items.Count == 0)
            {
                break;
            }
        }

        return new CompensationCloseAllResult
        {
            Closed = closed,
            AlreadyClosed = already,
            NothingToClose = nothing,
            NotEnded = notEnded,
            NotReady = notReady,
            Refused = refused,
            Skipped = skipped,
        };
    }

    public async Task<SaveResult> ReopenPeriodAsync(CompensationReopenRequest request, CancellationToken cancellationToken)
    {
        if (!await _db.Profiles.AnyAsync(p => p.Id == request.EmployeeId, cancellationToken))
        {
            return SaveResult.Missing();
        }

        // The employee's own closed period that starts on that day (their cycle gave its dates when it was closed).
        var start = request.PeriodStart.Date;
        var period = await _db.PayPeriods.AsNoTracking()
            .Where(p => p.EmployeeId == request.EmployeeId && p.StartDate == start)
            .Select(p => new { p.Id, p.IsClosed })
            .SingleOrDefaultAsync(cancellationToken);
        return period is { IsClosed: true }
            ? await _periods.ReopenAsync(period.Id, request.Reason, cancellationToken)
            : SaveResult.Invalid(nameof(CompensationReopenRequest.PeriodStart), "The pay period is not closed.");
    }

    private static CompensationOverviewItem ToOverview(CompensationReport report) => new()
    {
        EmployeeId = report.EmployeeId,
        EmployeeNumber = report.EmployeeNumber,
        EmployeeName = report.EmployeeName,
        ScheduleName = report.ScheduleName,
        PeriodStart = report.PeriodStart,
        PeriodEnd = report.PeriodEnd,
        PeriodHasEnded = report.PeriodHasEnded,
        IsClosed = report.IsClosed,
        NotReadyDays = report.NotReadyDays.Count,
        CanClose = report.CanClose,
        Summary = report.Summary,
    };

    /// <summary>
    /// Checks the lines of a request against the report: each must be a line that exists and can be decided now, with a choice it offers, once, and
    /// a note of at most 500 characters. A refusal is added to <paramref name="errors"/> under the line's key.
    /// </summary>
    private static List<Wanted> Validate(CompensationReport report, IReadOnlyList<CompensationLineDecision> items, HashSet<(DateTime Date, string LineKind)> chosen, Dictionary<string, string> errors)
    {
        var wanted = new List<Wanted>();
        foreach (var (item, index) in items.Select((l, i) => (l, i)))
        {
            var key = $"Lines[{index}]";
            var line = report.Lines.FirstOrDefault(l => l.Date.Date == item.Date.Date && l.LineKind == item.LineKind && !l.IsCoveredByLeave);
            var sick = item.Decision == CompensationCalculator.SickLeaveChoice;
            var decision = CompensationDecisionKind.Ignore;
            if (line is null || line.LineKind == CompensationLine.Penalty)
            {
                errors[key] = $"There is no {item.LineKind} line on {item.Date:yyyy-MM-dd} to decide.";
            }
            else if (!sick && (!Enum.TryParse(item.Decision, out decision) || !Enum.IsDefined(decision)))
            {
                errors[key] = $"'{item.Decision}' is not a decision. Use one of: {string.Join(", ", CompensationDecisionRequest.Decisions)}.";
            }
            else if (!line.AllowedDecisions.Contains(item.Decision))
            {
                errors[key] = line.AllowedDecisions.Count == 0
                    ? $"The {line.LineKind} line of {line.Date:yyyy-MM-dd} can't be decided now."
                    : $"{item.Decision} is not allowed for the {line.LineKind} line of {line.Date:yyyy-MM-dd}. Use one of: {string.Join(", ", line.AllowedDecisions)}.";
            }
            else if (!chosen.Add((line.Date.Date, line.LineKind)))
            {
                errors[key] = $"The {line.LineKind} line of {line.Date:yyyy-MM-dd} is decided twice in this request.";
            }
            else if (item.Note is { Length: > NoteMaxLength })
            {
                errors[key] = $"The note can be at most {NoteMaxLength} characters.";
            }
            else
            {
                if (sick)
                {
                    decision = CompensationDecisionKind.PaidLeave;
                }

                var leaveType = decision == CompensationDecisionKind.UnpaidLeave
                    ? nameof(LeaveType.Unpaid)
                    : sick
                        ? CompensationCalculator.SickLeaveType
                        : item.LeaveType ?? nameof(LeaveType.Annual);
                if (decision == CompensationDecisionKind.PaidLeave && !CompensationDecisionRequest.PaidLeaveTypes.Contains(leaveType, StringComparer.Ordinal))
                {
                    errors[key] = $"Paid leave can be {string.Join(", ", CompensationDecisionRequest.PaidLeaveTypes)}.";
                }
                else
                {
                    wanted.Add(new Wanted(line, decision, leaveType, string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim(), key, item.Decision));
                }
            }
        }

        return wanted;
    }

    private static string AbsentReason(HashSet<DateTime> dates)
    {
        var shown = string.Join(", ", dates.OrderBy(d => d).Take(5).Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        return $"{dates.Count} day(s) of the period have no punch and no leave decision yet ({shown}{(dates.Count > 5 ? ", ..." : string.Empty)}): decide them first.";
    }

    private static string? CannotCloseReason(bool hasEnded, DateTime end, List<DateTime> notReady)
    {
        if (!hasEnded)
        {
            return $"The period ends on {end:yyyy-MM-dd}: it can be closed once it has ended.";
        }

        if (notReady.Count == 0)
        {
            return null;
        }

        var shown = string.Join(", ", notReady.Take(5).Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        return $"{notReady.Count} day(s) of the period are not ready for payroll ({shown}{(notReady.Count > 5 ? ", ..." : string.Empty)}): settle their exceptions and approvals first.";
    }

    /// <summary>One page of the employees (by number, shorter numbers first, the id breaking ties) with each one's report; a page past the end is the last.</summary>
    private async Task<(List<CompensationReport> Reports, int Total, int Page, int PageSize)> PageOfReportsAsync(string? search, string? mode, DateTime? date, int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(pageSize <= 0 ? DefaultPageSize : pageSize, 1, MaxPageSize);
        var employees = Employees(search);
        var total = await employees.CountAsync(cancellationToken);
        var current = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));

        // Shorter employee numbers first, so 9 comes before 10; the id breaks every tie, so pages never overlap.
        var rows = await employees
            .OrderBy(p => p.EmployeeNumber.Length)
            .ThenBy(p => p.EmployeeNumber)
            .ThenBy(p => p.Id)
            .Skip((current - 1) * size)
            .Take(size)
            .Select(p => new Who(p.Id, p.EmployeeNumber, p.FirstName + " " + p.LastName, p.PayBasis == PayBasis.Hourly))
            .ToListAsync(cancellationToken);

        var reports = await ReportsAsync(rows, mode, date, cancellationToken);
        return (rows.Select(r => reports[r.Id]).ToList(), total, current, size);
    }

    private IQueryable<Profile> Employees(string? search)
    {
        var employees = _db.Profiles.AsNoTracking().Where(p => p.IsActive);
        if (string.IsNullOrWhiteSpace(search))
        {
            return employees;
        }

        // PostgreSQL compares text case-sensitively; lower-case both sides so search is not.
        var term = search.Trim().ToLowerInvariant();
        return employees.Where(p => p.EmployeeNumber.ToLower().Contains(term) || (p.FirstName + " " + p.LastName).ToLower().Contains(term));
    }

    /// <summary>The reports of these employees, each for their own period; employees with the same period are read together.</summary>
    private async Task<Dictionary<int, CompensationReport>> ReportsAsync(IReadOnlyList<Who> employees, string? mode, DateTime? date, CancellationToken cancellationToken)
    {
        var today = _clock.GetLocalNow().DateTime.Date;
        var ids = employees.Select(e => e.Id).ToList();
        var fallback = await _db.PayCycles.AsNoTracking().SingleOrDefaultAsync(c => c.EmployeeId == null, cancellationToken);
        var own = (await _db.PayCycles.AsNoTracking().Where(c => c.EmployeeId != null && ids.Contains(c.EmployeeId.Value)).ToListAsync(cancellationToken))
            .ToDictionary(c => c.EmployeeId!.Value);

        var containing = string.Equals(mode, IPayrollCompensationService.ContainingPeriod, StringComparison.OrdinalIgnoreCase);
        var latest = string.Equals(mode, IPayrollCompensationService.LatestPeriod, StringComparison.OrdinalIgnoreCase);
        var latestDays = latest
            ? (await _db.AttendanceDaySummaries.AsNoTracking()
                    .Where(s => ids.Contains(s.EmployeeId))
                    .GroupBy(s => s.EmployeeId)
                    .Select(g => new { EmployeeId = g.Key, Date = g.Max(s => s.AttendanceDate) })
                    .ToListAsync(cancellationToken))
                .ToDictionary(x => x.EmployeeId, x => x.Date.Date)
            : new Dictionary<int, DateTime>();

        var reports = new Dictionary<int, CompensationReport>();
        var groups = employees
            .Select(e =>
            {
                var cycle = own.GetValueOrDefault(e.Id) ?? fallback;
                var period = containing
                    ? PayCycleCalendar.PeriodContaining(cycle, date ?? today)
                    : latestDays.TryGetValue(e.Id, out var lastDay)
                        ? PayCycleCalendar.PeriodContaining(cycle, lastDay)
                        : PayCycleCalendar.LastFinished(cycle, today);
                return (Employee: e, Cycle: PayCycleCalendar.Describe(cycle), Period: period);
            })
            .GroupBy(x => x.Period);

        foreach (var group in groups)
        {
            var built = await BuildAsync(group.Select(x => (x.Employee, x.Cycle)).ToList(), group.Key.Start, group.Key.End, today, cancellationToken);
            foreach (var (id, report) in built)
            {
                reports[id] = report;
            }
        }

        return reports;
    }

    private async Task<Dictionary<int, CompensationReport>> BuildAsync(IReadOnlyList<(Who Employee, string Cycle)> employees, DateTime start, DateTime end, DateTime today, CancellationToken cancellationToken)
    {
        var ids = employees.Select(e => e.Employee.Id).ToList();
        var next = end.AddDays(1);

        // The days payroll may pay for, through the gate. A closed period is still shown (read-only), or its report would be empty.
        var payable = (await _extract.GetApprovedRecordsAsync(start, end, ids, true, cancellationToken)).ToLookup(d => d.EmployeeId);
        var calendar = await _absences.GetAsync(ids, start, end, cancellationToken);

        var summaries = await _db.AttendanceDaySummaries.AsNoTracking()
            .Where(s => ids.Contains(s.EmployeeId) && s.AttendanceDate >= start && s.AttendanceDate < next && s.Status != AttendanceRecordStatus.Calculated)
            .Select(s => new { s.EmployeeId, s.AttendanceDate })
            .ToListAsync(cancellationToken);
        var unsettled = await _db.AttendanceExceptions.AsNoTracking()
            .Where(e => ids.Contains(e.EmployeeId) && e.Status != AttendanceExceptionStatus.Closed && e.AttendanceDate >= start && e.AttendanceDate < next)
            .Select(e => new { e.EmployeeId, e.AttendanceDate, e.ExceptionType })
            .ToListAsync(cancellationToken);
        var closed = await _db.PayPeriods.AsNoTracking()
            .Where(p => p.IsClosed && p.StartDate <= end && p.EndDate >= start && (p.EmployeeId == null || ids.Contains(p.EmployeeId.Value)))
            .Select(p => new { p.EmployeeId, p.StartDate, p.EndDate })
            .ToListAsync(cancellationToken);

        var decisions = await _db.PayCompensationDecisions.AsNoTracking()
            .Where(d => ids.Contains(d.EmployeeId) && d.AttendanceDate >= start && d.AttendanceDate < next)
            .OrderBy(d => d.Id)
            .ToListAsync(cancellationToken);
        var allDrafts = await _db.PayCompensationDrafts.AsNoTracking()
            .Where(d => ids.Contains(d.EmployeeId) && d.AttendanceDate >= start && d.AttendanceDate < next)
            .OrderBy(d => d.Id)
            .ToListAsync(cancellationToken);
        var deciderIds = decisions.Select(d => d.DecidedById).Concat(allDrafts.Select(d => d.SavedById)).Distinct().ToList();
        var deciders = await _db.Profiles.AsNoTracking()
            .Where(p => deciderIds.Contains(p.Id))
            .Select(p => new { p.Id, Name = p.FirstName + " " + p.LastName })
            .ToDictionaryAsync(p => p.Id, p => p.Name.Trim(), cancellationToken);

        // A leave decision counts while at least one of the leaves it added still exists.
        var leaveIds = decisions.SelectMany(d => CompensationCalculator.ParseIds(d.LeaveIds)).Distinct().ToList();
        var existingLeaves = leaveIds.Count == 0
            ? new HashSet<int>()
            : (await _db.EmployeeLeaves.AsNoTracking().Where(l => leaveIds.Contains(l.Id)).Select(l => l.Id).ToListAsync(cancellationToken)).ToHashSet();

        var schedules = (await _db.TimeScheduleEmployees.AsNoTracking()
                .Where(e => ids.Contains(e.EmployeeId))
                .Join(_db.TimeSchedules.AsNoTracking(), e => e.TimeScheduleId, s => s.Id, (e, s) => new { e.EmployeeId, s.Title })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First().Title);

        var reports = new Dictionary<int, CompensationReport>();
        foreach (var (employee, cycle) in employees)
        {
            var policy = await _policies.ResolveAsync(employee.Id, cancellationToken);
            var days = payable[employee.Id].OrderBy(d => d.AttendanceDate).ToList();
            var periods = calendar.For(employee.Id);
            var mine = decisions.Where(d => d.EmployeeId == employee.Id).ToList();

            var lines = days
                .SelectMany(day => CompensationCalculator.LinesOf(employee.Hourly, policy, day, CompensationCalculator.IsHolidayOn(periods, day.AttendanceDate.Date), mine, deciders))
                .ToList();

            // A leave decision whose under time is gone is still a line: it was covered.
            lines.AddRange(mine
                .Where(d => d.Decision is CompensationDecisionKind.PaidLeave or CompensationDecisionKind.UnpaidLeave && CompensationCalculator.ParseIds(d.LeaveIds).Any(existingLeaves.Contains))
                .Select(d => CompensationCalculator.CoveredLine(d, deciders)));

            var isClosed = closed.Any(p => p.EmployeeId == employee.Id);

            // A day with no punch at all is not an exception here: it is under time to decide (with leave), unless a leave decision already covers it.
            var covered = mine
                .Where(d => d.Decision is CompensationDecisionKind.PaidLeave or CompensationDecisionKind.UnpaidLeave && CompensationCalculator.ParseIds(d.LeaveIds).Any(existingLeaves.Contains))
                .Select(d => d.AttendanceDate.Date)
                .ToHashSet();
            var absent = employee.Hourly || isClosed
                ? []
                : await AbsentLinesAsync(employee.Id, start, end, unsettled.Where(e => e.EmployeeId == employee.Id).Select(e => (e.AttendanceDate.Date, e.ExceptionType)).ToList(), days, periods, covered, mine, deciders, cancellationToken);
            lines.AddRange(absent);

            var drafts = allDrafts.Where(d => d.EmployeeId == employee.Id).ToList();
            var ordered = CompensationCalculator.Arrange(lines, isClosed, drafts);

            // The days with attendance data that payroll may not pay for yet; a day inside a period closed for the company is not waiting for anything.
            var payableDates = days.Select(d => d.AttendanceDate.Date).ToHashSet();
            var absentDates = absent.Select(l => l.Date.Date).ToHashSet();
            var absentUndecided = absent.Where(l => l.NeedsDecision).Select(l => l.Date.Date).ToHashSet();
            var notReady = summaries.Where(s => s.EmployeeId == employee.Id).Select(s => s.AttendanceDate.Date)
                .Concat(unsettled.Where(e => e.EmployeeId == employee.Id).Select(e => e.AttendanceDate.Date))
                .Distinct()
                .Where(d => !payableDates.Contains(d) && !absentDates.Contains(d) && !closed.Any(p => p.EmployeeId == null && p.StartDate.Date <= d && d <= p.EndDate.Date))
                .OrderBy(d => d)
                .ToList();

            var hasEnded = end < today;
            var cannotClose = isClosed ? null : CannotCloseReason(hasEnded, end, notReady) ?? (absentUndecided.Count > 0 ? AbsentReason(absentUndecided) : null);
            var latestDraft = ordered.Where(l => l.DraftDecision is not null).Select(l => drafts.FirstOrDefault(d => d.AttendanceDate.Date == l.Date.Date && d.LineKind.ToString() == l.LineKind)).Where(d => d is not null).MaxBy(d => d!.SavedAt);

            reports[employee.Id] = new CompensationReport
            {
                EmployeeId = employee.Id,
                EmployeeNumber = employee.Number,
                EmployeeName = employee.Name.Trim(),
                ScheduleName = schedules.GetValueOrDefault(employee.Id) ?? string.Empty,
                CycleDescription = cycle,
                PeriodStart = start,
                PeriodEnd = end,
                PeriodHasEnded = hasEnded,
                IsClosed = isClosed,
                Lines = ordered,
                Days = CompensationCalculator.DaysOf(days, ordered),
                Summary = CompensationCalculator.Summarise(days, ordered),
                NotReadyDays = notReady,
                DraftSavedAt = latestDraft?.SavedAt,
                DraftSavedByName = latestDraft is null ? null : deciders.GetValueOrDefault(latestDraft.SavedById),
                CanClose = !isClosed && cannotClose is null,
                CannotCloseReason = cannotClose,
            };
        }

        return reports;
    }

    /// <summary>
    /// The days of the period on which the employee had a shift and no punch at all. The engine raises a no-show exception for such a day; the
    /// report takes it out of the exceptions and treats the scheduled time as under time, to be covered by leave. A day with any other open exception,
    /// a day payroll already pays for and a day a leave decision covers is not one.
    /// </summary>
    private async Task<List<CompensationLine>> AbsentLinesAsync(
        int employeeId,
        DateTime start,
        DateTime end,
        List<(DateTime Date, AttendanceExceptionType Type)> open,
        IReadOnlyList<PayrollAttendanceDay> payable,
        IReadOnlyList<ExcusedPeriod> periods,
        HashSet<DateTime> covered,
        IReadOnlyList<PayCompensationDecision> decisions,
        IReadOnlyDictionary<int, string> deciders,
        CancellationToken cancellationToken)
    {
        var payableDates = payable.Select(d => d.AttendanceDate.Date).ToHashSet();
        var dates = open
            .GroupBy(o => o.Date)
            .Where(g => g.All(o => o.Type == AttendanceExceptionType.NoShow) && !payableDates.Contains(g.Key) && !covered.Contains(g.Key))
            .Select(g => g.Key)
            .OrderBy(d => d)
            .ToList();
        if (dates.Count == 0)
        {
            return [];
        }

        var resolved = (await _schedules.ResolveShiftsInRangeAsync(employeeId, start, end, cancellationToken)).ToDictionary(r => r.Date.Date);
        var lines = new List<CompensationLine>();
        foreach (var date in dates)
        {
            if (!resolved.TryGetValue(date, out var day))
            {
                continue;
            }

            var minutes = 0;
            foreach (var shift in day.Shifts)
            {
                var hours = shift.BreakTime ? Set.TimeSpan(shift.StartTime, shift.EndTime, shift.BreakStartTime, shift.BreakEndTime) : Set.TimeSpan(shift.StartTime, shift.EndTime);
                var excused = periods.Where(p => p.Kind == ExcusedKind.Leave && !p.IsWholeDay).Sum(p => p.OverlapMinutes(shift.StartsAt, shift.EndsAt));
                minutes += Math.Max(0, (int)Math.Round(hours * 60, MidpointRounding.AwayFromZero) - excused);
            }

            if (minutes > 0)
            {
                var scheduled = string.Join("; ", day.Shifts.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.StartsAt:HH:mm}–{s.EndsAt:HH:mm}")));
                lines.Add(CompensationCalculator.AbsentLine(date, scheduled, minutes, decisions, deciders));
            }
        }

        return lines;
    }

    private sealed record Who(int Id, string Number, string Name, bool Hourly);

    private sealed record Wanted(CompensationLine Line, CompensationDecisionKind Decision, string LeaveType, string? Note, string Key, string Choice);
}
