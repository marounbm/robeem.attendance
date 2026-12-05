using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using robeem.Application.HR.Absence;
using robeem.Application.Persistence;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class AttendanceRecordService : IAttendanceRecordService
{
    private const int MaxPageSize = 200;

    private readonly IRobeemDbContext _db;
    private readonly IAttendanceProcessingEngine _engine;
    private readonly IAttendanceAuditTrail _audit;
    private readonly IEmployeeAbsenceCalendar _absences;

    public AttendanceRecordService(IRobeemDbContext db, IAttendanceProcessingEngine engine, IAttendanceAuditTrail audit, IEmployeeAbsenceCalendar absences)
    {
        _db = db;
        _engine = engine;
        _audit = audit;
        _absences = absences;
    }

    public async Task<IReadOnlyList<EmployeeOption>> ListEmployeeOptionsAsync(ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        var employees = _db.Profiles.AsNoTracking();
        if (!viewer.IsHr)
        {
            var me = viewer.EmployeeId;
            var own = viewer.IsEmployee;
            var reports = viewer.IsManager;
            employees = employees.Where(p => (own && p.Id == me) || (reports && p.ManagerId == me));
        }

        // In the order the name is shown ("First Last (number)"), ignoring case, so the dropdown reads as sorted.
        var rows = await employees
            .OrderBy(p => p.FirstName.ToLower())
            .ThenBy(p => p.LastName.ToLower())
            .ThenBy(p => p.EmployeeNumber)
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.EmployeeNumber })
            .ToListAsync(cancellationToken);
        return rows.Select(p => new EmployeeOption { Id = p.Id, Name = $"{p.FirstName} {p.LastName} ({p.EmployeeNumber})" }).ToList();
    }

    public async Task<PagedResult<RecordDayListItem>> ListDaysAsync(RecordFilter filter, ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        var days = _db.AttendanceDaySummaries.AsNoTracking();

        // The scope first: HR sees everyone; otherwise the viewer's own and, as a manager, their direct reports'.
        if (!viewer.IsHr)
        {
            var me = viewer.EmployeeId;
            var own = viewer.IsEmployee;
            var reports = viewer.IsManager;
            days = days.Where(d => (own && d.EmployeeId == me) || (reports && d.Employee!.ManagerId == me));
        }

        if (filter.From is { } from)
        {
            var first = from.Date;
            days = days.Where(d => d.AttendanceDate >= first);
        }

        if (filter.To is { } to)
        {
            var last = to.Date;
            days = days.Where(d => d.AttendanceDate <= last);
        }

        if (filter.EmployeeId is { } employeeId)
        {
            days = days.Where(d => d.EmployeeId == employeeId);
        }

        if (filter.Status is { } status)
        {
            // A day with nothing to review (Calculated) is shown as Approved, so the Approved filter finds it too.
            days = status == AttendanceRecordStatus.Approved
                ? days.Where(d => d.Status == AttendanceRecordStatus.Approved || d.Status == AttendanceRecordStatus.Calculated)
                : days.Where(d => d.Status == status);
        }

        // A day approved (or with nothing to review) that worked less than scheduled, with no exception open on it, is shown as Under timed.
        if (filter.UnderTime is { } underTime)
        {
            days = underTime
                ? days.Where(d => (d.Status == AttendanceRecordStatus.Approved || d.Status == AttendanceRecordStatus.Calculated) && d.ExceptionCount == 0 && d.TotalUndertimeHours > TimeSpan.Zero)
                : days.Where(d => !((d.Status == AttendanceRecordStatus.Approved || d.Status == AttendanceRecordStatus.Calculated) && d.ExceptionCount == 0 && d.TotalUndertimeHours > TimeSpan.Zero));
        }

        // A day whose current calculation used a punch type that was inferred, not given by the machine or a person: the days the list marks with a dot.
        if (filter.Inferred is { } inferred)
        {
            days = days.Where(d => _db.AttendanceRecords.Any(r =>
                r.IsCurrent
                && r.EmployeeId == d.EmployeeId
                && r.AttendanceDate == d.AttendanceDate
                && (r.ActualCheckInSource == AttendancePunchSource.Inferred
                    || r.ActualCheckOutSource == AttendancePunchSource.Inferred
                    || r.ActualBreakOutSource == AttendancePunchSource.Inferred
                    || r.ActualBreakInSource == AttendancePunchSource.Inferred)) == inferred);
        }

        // A day with overtime: work over the schedule, or all the work of a day off or a holiday.
        if (filter.Overtime is { } overtime)
        {
            days = overtime
                ? days.Where(d => d.TotalOvertimeHours > TimeSpan.Zero)
                : days.Where(d => d.TotalOvertimeHours <= TimeSpan.Zero);
        }

        // The number of punches that count on the day, as the list's Punches column counts them.
        if (filter.MinPunches is { } minPunches)
        {
            days = days.Where(d => _db.NormalizedAttendanceTransactions.Count(n =>
                n.EmployeeId == d.EmployeeId
                && n.AttendanceDate == d.AttendanceDate
                && n.DuplicateStatus == DuplicateStatus.Unique
                && n.ProcessingStatus != NormalizedTransactionProcessingStatus.Excluded
                && n.ExceptionStatus != TransactionExceptionStatus.FlaggedUnrecognizedDevice) >= minPunches);
        }

        if (filter.MaxPunches is { } maxPunches)
        {
            days = days.Where(d => _db.NormalizedAttendanceTransactions.Count(n =>
                n.EmployeeId == d.EmployeeId
                && n.AttendanceDate == d.AttendanceDate
                && n.DuplicateStatus == DuplicateStatus.Unique
                && n.ProcessingStatus != NormalizedTransactionProcessingStatus.Excluded
                && n.ExceptionStatus != TransactionExceptionStatus.FlaggedUnrecognizedDevice) <= maxPunches);
        }

        if (filter.OnlyWithExceptions)
        {
            days = days.Where(d => d.ExceptionCount > 0);
        }

        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var total = await days.CountAsync(cancellationToken);

        // A page past the end (a filter that narrowed the list since the link was made) is answered with the last page.
        var page = Math.Clamp(filter.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));

        var rows = await Sorted(days, filter.Sort, filter.Descending)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new RecordDayListItem
            {
                EmployeeId = d.EmployeeId,
                IsViewersOwnDay = d.EmployeeId == viewer.EmployeeId,
                EmployeeNumber = d.Employee!.EmployeeNumber,
                EmployeeName = d.Employee.FirstName + " " + d.Employee.LastName,
                AttendanceDate = d.AttendanceDate,
                TotalWorkingHours = d.TotalWorkingHours,
                TotalOvertimeHours = d.TotalOvertimeHours,
                TotalBreakHours = d.TotalBreakHours,
                TotalTimeOffHours = d.TotalTimeOffHours,
                TotalUndertimeHours = d.TotalUndertimeHours,
                ShiftCount = d.ShiftCount,
                PunchCount = _db.NormalizedAttendanceTransactions.Count(n =>
                    n.EmployeeId == d.EmployeeId
                    && n.AttendanceDate == d.AttendanceDate
                    && n.DuplicateStatus == DuplicateStatus.Unique
                    && n.ProcessingStatus != NormalizedTransactionProcessingStatus.Excluded
                    && n.ExceptionStatus != TransactionExceptionStatus.FlaggedUnrecognizedDevice),
                ExceptionCount = d.ExceptionCount,
                HasPendingApproval = _db.AttendanceApprovals.Any(a =>
                    a.Type == AttendanceApprovalType.Correction
                    && a.Status == AttendanceApprovalStatus.Pending
                    && a.EmployeeId == d.EmployeeId
                    && a.AttendanceDate == d.AttendanceDate),
                HasInferredPunches = _db.AttendanceRecords.Any(r =>
                    r.IsCurrent
                    && r.EmployeeId == d.EmployeeId
                    && r.AttendanceDate == d.AttendanceDate
                    && (r.ActualCheckInSource == AttendancePunchSource.Inferred
                        || r.ActualCheckOutSource == AttendancePunchSource.Inferred
                        || r.ActualBreakOutSource == AttendancePunchSource.Inferred
                        || r.ActualBreakInSource == AttendancePunchSource.Inferred)),
                Status = d.Status.ToString(),
            })
            .ToListAsync(cancellationToken);

        await AddSequencesAsync(_db, rows, cancellationToken);
        return new PagedResult<RecordDayListItem> { Items = rows, Total = total, Page = page, PageSize = pageSize };
    }

    public async Task<RecordDayDetail?> GetDayAsync(int employeeId, DateTime date, ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        var employee = await _db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == employeeId, cancellationToken);
        if (employee is null || !CanSee(viewer, employee))
        {
            return null;
        }

        var day = date.Date;

        // The punches are a direct read of normalized attendance outside the engine: audited, and
        // saved before the read, so the read is on record even if it then fails.
        _audit.Record(AttendanceAuditActions.AttendanceDataRead, nameof(NormalizedAttendanceTransaction), null, $"Punches of employee {employeeId} on {day:yyyy-MM-dd}.");
        await _db.SaveChangesAsync(cancellationToken);

        var summary = await _db.AttendanceDaySummaries.AsNoTracking().SingleOrDefaultAsync(s => s.EmployeeId == employeeId && s.AttendanceDate == day, cancellationToken);

        var records = await _db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.AttendanceDate == day)
            .Select(r => new { Record = r, ShiftTitle = r.TimeScheduleShift == null ? null : r.TimeScheduleShift.Title })
            .ToListAsync(cancellationToken);

        // A review is decided in one step, by the manager or by HR: the step that was taken is the decision.
        var reviews = (await _db.AttendanceApprovals.AsNoTracking()
            .Where(a => a.Type == AttendanceApprovalType.Review
                && a.EmployeeId == employeeId
                && a.AttendanceDate == day
                && (a.Status == AttendanceApprovalStatus.Approved || a.Status == AttendanceApprovalStatus.Rejected))
            .Select(a => new
            {
                a.Id,
                a.AttendanceRecordId,
                a.Status,
                ByHr = a.HrDecision != null,
                DecidedAt = a.HrDecision != null ? a.HrDecidedAt : a.ManagerDecidedAt,
                a.Reason,
                a.OvertimeMinutes,
                By = a.HrDecision != null
                    ? a.HrDecidedBy!.FirstName + " " + a.HrDecidedBy.LastName
                    : a.ManagerDecidedBy!.FirstName + " " + a.ManagerDecidedBy.LastName,
            })
            .ToListAsync(cancellationToken))
            .OrderBy(d => d.DecidedAt).ThenBy(d => d.Id)
            .ToList();

        var exceptions = await _db.AttendanceExceptions.AsNoTracking()
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == day)
            .OrderBy(e => e.Id)
            .Select(e => new { e, ShiftTitle = e.TimeScheduleShift != null ? e.TimeScheduleShift.Title : null })
            .ToListAsync(cancellationToken);

        var corrections = await _db.AttendanceCorrections.AsNoTracking()
            .Where(c => c.EmployeeId == employeeId && c.AttendanceDate == day)
            .OrderBy(c => c.RequestedAt).ThenBy(c => c.Id)
            .Select(c => new
            {
                Correction = c,
                Approval = c.AttendanceApproval!,
                RequestedBy = c.RequestedByEmployee!.FirstName + " " + c.RequestedByEmployee.LastName,
                ManagerBy = c.AttendanceApproval!.ManagerDecidedBy == null ? null : c.AttendanceApproval.ManagerDecidedBy.FirstName + " " + c.AttendanceApproval.ManagerDecidedBy.LastName,
                HrBy = c.AttendanceApproval.HrDecidedBy == null ? null : c.AttendanceApproval.HrDecidedBy.FirstName + " " + c.AttendanceApproval.HrDecidedBy.LastName,
            })
            .ToListAsync(cancellationToken);

        // A session that runs past midnight (a night shift, or hourly staff who clock in at 22:28 and out at 06:31) belongs to the day it began
        // on, while its check-out is dated the day it happened. So the day lists the punches of its own date and also those its sessions
        // carry into the next one, and says which of them belong to the day before.
        var sessions = await _db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId
                && r.IsCurrent
                && r.AttendanceDate >= day.AddDays(-1)
                && r.AttendanceDate <= day
                && r.ActualCheckIn != null
                && r.ActualCheckOut != null
                && r.ActualCheckOut >= day)
            .Select(r => new { r.AttendanceDate, In = r.ActualCheckIn!.Value, Out = r.ActualCheckOut!.Value })
            .ToListAsync(cancellationToken);
        var carriedUntil = sessions.Where(s => s.AttendanceDate == day).Select(s => (DateTime?)s.Out).Max();

        // Ordered in memory by the instant: not every database can order by a DateTimeOffset.
        var onTheDay = _db.NormalizedAttendanceTransactions.AsNoTracking().Where(n => n.EmployeeId == employeeId);
        onTheDay = carriedUntil is { } until
            ? onTheDay.Where(n => n.AttendanceDate == day || (n.EventTimestampLocal >= day && n.EventTimestampLocal <= until))
            : onTheDay.Where(n => n.AttendanceDate == day);
        var punches = (await onTheDay
            .Select(n => new { Punch = n, DeviceName = n.Device == null ? null : n.Device.Title })
            .ToListAsync(cancellationToken))
            .OrderBy(x => x.Punch.EventTimestampUtc).ThenBy(x => x.Punch.Id)
            .ToList();

        // A punch of the day's own date stays whatever holds it; one of another date is listed only when a session of this day holds it.
        bool HeldByThisDay(DateTime at) => sessions.Any(s => s.AttendanceDate == day && s.In <= at && at <= s.Out);

        // It counts for the day before when a session of that day holds it and none of this day's does.
        DateTime? CountedFor(DateTime at) =>
            HeldByThisDay(at) ? null : sessions.FirstOrDefault(s => s.AttendanceDate < day && s.In <= at && at <= s.Out)?.AttendanceDate;
        punches = punches.Where(x => x.Punch.AttendanceDate == day || HeldByThisDay(x.Punch.EventTimestampLocal)).ToList();

        // The calendar says which stretches of the day are excused; the leave rows say what HR entered (the whole period and the note).
        var leaves = await _db.EmployeeLeaves.AsNoTracking()
            .Where(l => l.EmployeeId == employeeId && l.EndDate >= day.AddDays(-1) && l.StartDate <= day)
            .OrderBy(l => l.StartDate).ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);

        var timeOff = (await _absences.GetAsync([employeeId], day, day, cancellationToken)).For(employeeId)
            .Where(p => p.Overlaps(day, day.AddDays(1)))
            .OrderBy(p => p.Start)
            .ThenBy(p => p.Kind)
            .Select(p =>
            {
                var leave = p.Kind == ExcusedKind.Leave
                    ? leaves.FirstOrDefault(l => l.LeaveType.ToString() == p.Reference && l.StartDate.Date <= p.Start.Date && p.Start.Date <= l.EndDate.Date)
                    : null;
                return new RecordTimeOffItem
                {
                    Kind = p.Kind.ToString(),
                    Reference = p.Reference,
                    Start = p.Start,
                    End = p.End,
                    IsWholeDay = p.IsWholeDay,
                    LeaveStartDate = leave?.StartDate.Date,
                    LeaveEndDate = leave?.EndDate.Date,
                    Notes = leave?.Notes,
                };
            })
            .ToList();

        return new RecordDayDetail
        {
            EmployeeId = employee.Id,
            EmployeeNumber = employee.EmployeeNumber,
            EmployeeName = $"{employee.FirstName} {employee.LastName}",
            AttendanceDate = day,
            Processed = summary is not null,
            TotalWorkingHours = summary?.TotalWorkingHours ?? TimeSpan.Zero,
            TotalOvertimeHours = summary?.TotalOvertimeHours ?? TimeSpan.Zero,
            TotalBreakHours = summary?.TotalBreakHours ?? TimeSpan.Zero,
            TotalUndertimeHours = summary?.TotalUndertimeHours ?? TimeSpan.Zero,
            ExceptionCount = summary?.ExceptionCount ?? 0,
            Status = (summary?.Status ?? AttendanceRecordStatus.Calculated).ToString(),
            TimeOff = timeOff,
            Versions = records
                .OrderBy(r => r.Record.ScheduledStart ?? r.Record.ActualCheckIn ?? day)
                .ThenBy(r => r.Record.TimeScheduleShiftId)
                .ThenByDescending(r => r.Record.Version)
                .Select(r => Version(r.Record, r.ShiftTitle, reviews.Where(d => d.AttendanceRecordId == r.Record.Id)
                    .Select(d => new RecordReviewItem
                    {
                        Outcome = d.Status.ToString(),
                        DecidedByName = d.By,
                        DecidedByRole = d.ByHr ? "HR" : "Manager",
                        DecidedAt = d.DecidedAt ?? default,
                        Reason = d.Reason,
                        OvertimeMinutes = d.OvertimeMinutes,
                    })
                    .ToList()))
                .ToList(),
            Exceptions = exceptions
                .Select(x => new ExceptionListItem
                {
                    Id = x.e.Id,
                    EmployeeId = x.e.EmployeeId,
                    EmployeeName = $"{employee.FirstName} {employee.LastName}",
                    AttendanceDate = x.e.AttendanceDate,
                    ShiftTitle = x.ShiftTitle,
                    ExceptionType = x.e.ExceptionType.ToString(),
                    MissingEventType = x.e.MissingEventType?.ToString(),
                    Status = x.e.Status.ToString(),
                    Description = x.e.Description,
                    DetectedAt = x.e.DetectedAt,
                    ResolvedAt = x.e.ResolvedAt,
                    ResolutionMethod = x.e.ResolutionMethod?.ToString(),
                    ResolutionNote = x.e.ResolutionNote,
                    RelatedPunchType = x.e.RelatedEventType?.ToString(),
                    RelatedPunchAt = x.e.RelatedEventAt,
                    SuggestedEventTypes = AttendanceExceptionRules.Suggested(x.e.SuggestedEventTypes),
                    CanPropose = AttendanceExceptionRules.CanPropose(x.e.ExceptionType, x.e.Status, x.e.EmployeeId, viewer.EmployeeId, x.e.SuggestedEventTypes),
                    CanCorrect = AttendanceExceptionRules.CanCorrect(x.e.Status, x.e.EmployeeId, employee.ManagerId, viewer),
                    CanAccept = AttendanceExceptionRules.CanAccept(x.e.ExceptionType, x.e.Status, x.e.EmployeeId, employee.ManagerId, viewer),
                })
                .ToList(),
            Corrections = corrections
                .Select(x => new RecordCorrectionItem
                {
                    Id = x.Correction.Id,
                    Kind = x.Correction.Kind.ToString(),
                    OriginalEventType = x.Correction.OriginalEventType?.ToString(),
                    CorrectedEventType = x.Correction.CorrectedEventType.ToString(),
                    ProposedValue = x.Correction.ProposedValue,
                    Justification = x.Correction.Justification,
                    RequestedByName = x.RequestedBy,
                    RequestedAt = x.Correction.RequestedAt,
                    ApprovalWorkflow = x.Approval.Workflow.ToString(),
                    Status = x.Approval.Status.ToString(),
                    ManagerDecision = x.Approval.ManagerDecision?.ToString(),
                    ManagerDecidedByName = x.ManagerBy,
                    HrDecision = x.Approval.HrDecision?.ToString(),
                    HrDecidedByName = x.HrBy,
                    AppliedAt = x.Approval.AppliedAt,
                })
                .ToList(),
            Punches = punches
                .Select(x => new RecordPunchItem
                {
                    Id = x.Punch.Id,
                    LocalTime = x.Punch.EventTimestampLocal,
                    TimeZoneId = x.Punch.TimeZoneId,
                    EventType = x.Punch.NormalizedEventType.ToString(),
                    OriginalEventType = x.Punch.OriginalEventType,
                    DeviceName = x.DeviceName,
                    Confidence = x.Punch.ConfidenceStatus.ToString(),
                    DuplicateStatus = x.Punch.DuplicateStatus.ToString(),
                    CountedForDate = CountedFor(x.Punch.EventTimestampLocal),
                })
                .ToList(),
        };
    }

    public async Task<ReprocessResponse?> ReprocessAsync(int employeeId, DateTime date, CancellationToken cancellationToken)
    {
        if (!await _db.Profiles.AnyAsync(p => p.Id == employeeId, cancellationToken))
        {
            return null;
        }

        var day = date.Date;
        var result = await _engine.ProcessEmployeeDayAsync(employeeId, day, cancellationToken);

        _audit.Record(
            AttendanceAuditActions.DayReprocessed,
            nameof(Profile),
            employeeId,
            $"Reprocessed {day:yyyy-MM-dd}: {result.RecordsWritten} written, {result.RecordsUnchanged} unchanged, {result.RecordsRetired} retired, {result.ExceptionsRaised} exception(s) raised, {result.ExceptionsResolved} resolved.");
        await _db.SaveChangesAsync(cancellationToken);

        return new ReprocessResponse
        {
            RecordsWritten = result.RecordsWritten,
            RecordsUnchanged = result.RecordsUnchanged,
            RecordsRetired = result.RecordsRetired,
            ExceptionsRaised = result.ExceptionsRaised,
            ExceptionsResolved = result.ExceptionsResolved,
        };
    }

    /// <summary>
    /// The days in the order asked for. Whatever the column, ties are broken by date, then employee name, then id, always the same way round,
    /// so a page never overlaps the next and the order is the same on every request.
    /// </summary>
    /// <summary>
    /// Tells each day which sequence it is in: the cycle of its employee's time schedule. Staff paid by the hour, or on no schedule, are never compared with
    /// one, so their sequence is the calendar week.
    /// </summary>
    private static async Task AddSequencesAsync(IRobeemDbContext db, List<RecordDayListItem> rows, CancellationToken cancellationToken)
    {
        var employeeIds = rows.Select(r => r.EmployeeId).Distinct().ToList();
        if (employeeIds.Count == 0)
        {
            return;
        }

        var hourly = (await db.Profiles.AsNoTracking().Where(p => employeeIds.Contains(p.Id) && p.PayBasis == PayBasis.Hourly).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();
        var assignments = await db.TimeScheduleEmployees.AsNoTracking()
            .Where(a => employeeIds.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.TimeScheduleId })
            .ToListAsync(cancellationToken);
        var scheduleIds = assignments.Select(a => a.TimeScheduleId).Distinct().ToList();
        var schedules = await db.TimeSchedules.AsNoTracking().Where(s => scheduleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var scheduleOf = assignments
            .Where(a => !hourly.Contains(a.EmployeeId) && schedules.ContainsKey(a.TimeScheduleId))
            .ToDictionary(a => a.EmployeeId, a => schedules[a.TimeScheduleId]);

        foreach (var row in rows)
        {
            row.SequenceNumber = ScheduleSequences.NumberOf(scheduleOf.GetValueOrDefault(row.EmployeeId), row.AttendanceDate);
        }
    }

    private static IQueryable<AttendanceDaySummary> Sorted(IQueryable<AttendanceDaySummary> days, RecordSortField sort, bool descending)
    {
        IOrderedQueryable<AttendanceDaySummary> By<TKey>(Expression<Func<AttendanceDaySummary, TKey>> key) =>
            descending ? days.OrderByDescending(key) : days.OrderBy(key);

        var ordered = sort switch
        {
            RecordSortField.Employee => By(d => d.Employee!.LastName).ThenBy(d => d.Employee!.FirstName),
            RecordSortField.Worked => By(d => d.TotalWorkingHours),
            RecordSortField.Overtime => By(d => d.TotalOvertimeHours),
            RecordSortField.Break => By(d => d.TotalBreakHours),
            RecordSortField.TimeOff => By(d => d.TotalTimeOffHours),
            RecordSortField.Undertime => By(d => d.TotalUndertimeHours),
            RecordSortField.Exceptions => By(d => d.ExceptionCount),
            RecordSortField.Status => By(d => d.Status),
            _ => By(d => d.AttendanceDate),
        };

        if (sort != RecordSortField.Date)
        {
            ordered = ordered.ThenBy(d => d.AttendanceDate);
        }

        if (sort != RecordSortField.Employee)
        {
            ordered = ordered.ThenBy(d => d.Employee!.LastName).ThenBy(d => d.Employee!.FirstName);
        }

        return ordered.ThenBy(d => d.EmployeeId);
    }

    private static bool CanSee(ExceptionViewer viewer, Profile employee) =>
        viewer.IsHr
        || (viewer.IsEmployee && employee.Id == viewer.EmployeeId)
        || (viewer.IsManager && employee.ManagerId == viewer.EmployeeId);

    private static RecordVersionItem Version(AttendanceRecord r, string? shiftTitle, IReadOnlyList<RecordReviewItem> reviews) => new()
    {
        Id = r.Id,
        Version = r.Version,
        IsCurrent = r.IsCurrent,
        SupersededByRecordId = r.SupersededByRecordId,
        ShiftTitle = shiftTitle,
        ScheduledStart = r.ScheduledStart,
        ScheduledEnd = r.ScheduledEnd,
        ActualCheckIn = r.ActualCheckIn,
        ActualCheckInSource = r.ActualCheckInSource?.ToString(),
        ActualCheckOut = r.ActualCheckOut,
        ActualCheckOutSource = r.ActualCheckOutSource?.ToString(),
        ActualBreakOut = r.ActualBreakOut,
        ActualBreakOutSource = r.ActualBreakOutSource?.ToString(),
        ActualBreakIn = r.ActualBreakIn,
        ActualBreakInSource = r.ActualBreakInSource?.ToString(),
        WorkingHours = r.WorkingHours,
        BreakDuration = r.BreakDuration,
        LateMinutes = r.LateMinutes,
        EarlyDepartureMinutes = r.EarlyDepartureMinutes,
        OvertimeMinutes = r.OvertimeMinutes,
        BreakFindings = Enum.GetValues<BreakFindings>().Where(f => f != BreakFindings.None && r.BreakFindings.HasFlag(f)).Select(f => f.ToString()).ToList(),
        Status = r.Status.ToString(),
        Reviews = reviews,
    };
}
