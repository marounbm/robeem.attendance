using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using robeem.Application.Common;
using robeem.Application.Persistence;
using robeem.Contracts.Attendance;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class AttendanceDayCorrectionService : IAttendanceDayCorrectionService
{
    private const int JustificationMaxLength = 1000;
    private const string EditsKey = "Edits";

    // How long after the end of a shift that runs past midnight its punches are still shown.
    private static readonly TimeSpan LateWindow = TimeSpan.FromHours(4);

    private static readonly NormalizedEventType[] AttendanceTypes =
    [
        NormalizedEventType.CheckIn,
        NormalizedEventType.BreakOut,
        NormalizedEventType.BreakIn,
        NormalizedEventType.CheckOut,
    ];

    private readonly IRobeemDbContext _db;
    private readonly IScheduleResolutionService _schedules;
    private readonly IAttendanceExceptionQuery _exceptions;
    private readonly IAttendancePolicyResolver _policies;
    private readonly IRuleSetProvider _ruleSets;
    private readonly IAttendanceAuditTrail _audit;
    private readonly IAttendanceProcessingEngine _engine;
    private readonly TimeProvider _clock;

    public AttendanceDayCorrectionService(
        IRobeemDbContext db,
        IScheduleResolutionService schedules,
        IAttendanceExceptionQuery exceptions,
        IAttendancePolicyResolver policies,
        IRuleSetProvider ruleSets,
        IAttendanceAuditTrail audit,
        IAttendanceProcessingEngine engine,
        TimeProvider clock)
    {
        _db = db;
        _schedules = schedules;
        _exceptions = exceptions;
        _policies = policies;
        _ruleSets = ruleSets;
        _audit = audit;
        _engine = engine;
        _clock = clock;
    }

    public async Task<DayCorrectionView?> GetDayAsync(int employeeId, DateTime date, ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        if (await LoadAsync(employeeId, date.Date, viewer, cancellationToken) is not { } data)
        {
            return null;
        }

        data.View.Draft = await ReadDraftAsync(data, employeeId, date.Date, viewer, cancellationToken);
        return data.View;
    }

    public async Task<SaveResult> ProposeAsync(int employeeId, DayCorrectionRequest request, ExceptionViewer requestedBy, CancellationToken cancellationToken)
    {
        var employee = await _db.Profiles.AsNoTracking().Include(p => p.Manager).SingleOrDefaultAsync(p => p.Id == employeeId, cancellationToken);
        if (employee is null && employeeId == requestedBy.EmployeeId)
        {
            return SaveResult.Missing();
        }

        if (employee is null || !AttendanceExceptionRules.MayCorrectDayOf(employeeId, employee.ManagerId, requestedBy))
        {
            return SaveResult.Invalid(CorrectionErrorKeys.RequestedBy, "A day can only be corrected by the employee it belongs to, by their manager, or by HR.");
        }

        var onBehalf = employeeId != requestedBy.EmployeeId;
        var day = request.Date.Date;
        if (await LoadAsync(employeeId, day, requestedBy, cancellationToken) is not { } data)
        {
            return SaveResult.Missing();
        }

        var errors = new Dictionary<string, string>();
        var justification = (request.Justification ?? string.Empty).Trim();
        if (justification.Length > JustificationMaxLength)
        {
            errors[nameof(DayCorrectionRequest.Justification)] = $"The justification can be at most {JustificationMaxLength} characters.";
        }
        else if (onBehalf && justification.Length == 0)
        {
            errors[nameof(DayCorrectionRequest.Justification)] = "Say why you are correcting this day for the employee: the reason is kept with the correction.";
        }

        if (await AttendanceStartDate.ReadAsync(_db, cancellationToken) is { } startDate && AttendanceStartDate.IsBefore(day, startDate))
        {
            errors["Date"] = AttendanceStartDate.DayMessage(startDate);
        }
        else if (!data.View.CanCorrect)
        {
            errors["Date"] = data.View.CannotCorrectReason ?? "This day can't be corrected now.";
        }

        var rows = new List<AttendanceCorrection>();
        if (request.Edits.Count == 0)
        {
            errors[EditsKey] = "Choose at least one change: change a punch, add a missing one, or ignore one.";
        }
        else if (errors.Count == 0)
        {
            await ValidateEditsAsync(request, data, day, employeeId, $"employee:{requestedBy.EmployeeId}", rows, errors, cancellationToken);
        }

        if (errors.Count > 0)
        {
            return SaveResult.Invalid(errors);
        }

        // Sending the correction finishes the sender's draft of the day.
        _db.AttendanceCorrectionDrafts.RemoveRange(await _db.AttendanceCorrectionDrafts
            .Where(d => d.EmployeeId == employeeId && d.AttendanceDate == day && d.SavedById == requestedBy.EmployeeId)
            .ToListAsync(cancellationToken));

        var policy = await _policies.ResolveAsync(employeeId, cancellationToken);
        var now = _clock.GetLocalNow().DateTime;

        // The request is one approval; its edits are the rows that point to it, decided together.
        var approval = ApprovalRules.NewCorrectionApproval(employeeId, day, requestedBy.EmployeeId, now, policy.CorrectionApprovalWorkflow);
        foreach (var row in rows)
        {
            row.AttendanceApproval = approval;
            row.EmployeeId = employeeId;
            row.AttendanceDate = day;
            row.Justification = justification;
            row.RequestedByEmployeeId = requestedBy.EmployeeId;
            row.RequestedAt = now;
        }

        _db.AttendanceApprovals.Add(approval);
        _db.AttendanceCorrections.AddRange(rows);

        // Someone who corrects the day for the employee takes the steps they hold: nobody decides their own request, so the steps that
        // would have been theirs to decide are decided by sending it.
        var complete = onBehalf && ApprovalRules.TakeProposerSteps(approval, employee, requestedBy, now);
        var actor = $"employee:{requestedBy.EmployeeId}";
        var by = onBehalf ? $" on behalf of employee {employeeId}" : string.Empty;
        var open = await _db.AttendanceExceptions
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == day && e.Status == AttendanceExceptionStatus.Open)
            .ToListAsync(cancellationToken);

        if (complete)
        {
            // Every step is taken: apply, close the exceptions and calculate the day again as one unit, as a decision does.
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            await CorrectionApplier.ApplyAsync(_db, _audit, _engine, approval, rows, open, actor, $"Proposed and approved by employee {requestedBy.EmployeeId}{by} ({rows.Count} edit(s))", now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return SaveResult.Success(rows[0].Id);
        }

        // The day's open exceptions wait for the decision together.
        foreach (var exception in open)
        {
            exception.Status = AttendanceExceptionStatus.PendingCorrection;
            _audit.Record(AttendanceAuditActions.ExceptionStatusChanged, nameof(AttendanceException), exception.Id, $"Open -> PendingCorrection: a correction of the day ({rows.Count} edit(s)) was proposed{by}.", actor);
        }

        await ExceptionGroupSync.ApplyAsync(_db, _audit, employeeId, day, [], cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.FlushNewAsync(cancellationToken);
        return SaveResult.Success(rows[0].Id);
    }

    public async Task<SaveResult> SaveDraftAsync(int employeeId, DayCorrectionRequest request, ExceptionViewer savedBy, CancellationToken cancellationToken)
    {
        var employee = await _db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == employeeId, cancellationToken);
        if (employee is null && employeeId == savedBy.EmployeeId)
        {
            return SaveResult.Missing();
        }

        if (employee is null || !AttendanceExceptionRules.MayCorrectDayOf(employeeId, employee.ManagerId, savedBy))
        {
            return SaveResult.Invalid(CorrectionErrorKeys.RequestedBy, "A day can only be corrected by the employee it belongs to, by their manager, or by HR.");
        }

        var day = request.Date.Date;
        var justification = (request.Justification ?? string.Empty).Trim();
        var errors = new Dictionary<string, string>();
        if (justification.Length > AttendanceCorrectionDraft.JustificationMaxLength)
        {
            errors[nameof(DayCorrectionRequest.Justification)] = $"The justification can be at most {AttendanceCorrectionDraft.JustificationMaxLength} characters.";
        }

        var known = new[] { DayCorrectionRequest.Change, DayCorrectionRequest.Ignore, DayCorrectionRequest.Add };
        var json = JsonSerializer.Serialize(request.Edits);
        if (request.Edits.Any(e => !known.Contains(e.Action)))
        {
            errors[EditsKey] = "An edit of the draft is not a change, an ignore or an addition of a punch.";
        }
        else if (json.Length > AttendanceCorrectionDraft.EditsMaxLength)
        {
            errors[EditsKey] = "The draft has too many changes to be kept. Send it, or make fewer changes.";
        }

        if (errors.Count > 0)
        {
            return SaveResult.Invalid(errors);
        }

        var existing = await _db.AttendanceCorrectionDrafts
            .SingleOrDefaultAsync(d => d.EmployeeId == employeeId && d.AttendanceDate == day && d.SavedById == savedBy.EmployeeId, cancellationToken);
        if (request.Edits.Count == 0 && justification.Length == 0)
        {
            // Nothing to keep: saving an empty form throws the draft away.
            if (existing is not null)
            {
                _db.AttendanceCorrectionDrafts.Remove(existing);
                await _db.SaveChangesAsync(cancellationToken);
            }

            return SaveResult.Success(0);
        }

        if (existing is null)
        {
            existing = new AttendanceCorrectionDraft { EmployeeId = employeeId, AttendanceDate = day, SavedById = savedBy.EmployeeId };
            _db.AttendanceCorrectionDrafts.Add(existing);
        }

        existing.Justification = justification.Length == 0 ? null : justification;
        existing.EditsJson = json;
        existing.SavedAt = _clock.GetLocalNow().DateTime;
        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(existing.Id);
    }

    private static string? ParseEventType(string? name, out NormalizedEventType type)
    {
        type = default;
        return Enum.TryParse(name, ignoreCase: true, out type) && AttendanceTypes.Contains(type)
            ? null
            : $"'{name}' is not a type of punch. Use one of: {string.Join(", ", AttendanceTypes)}.";
    }

    /// <summary>
    /// Gets what the day still lacks once the edits are applied: a required punch type that no counted punch has, once for each shift that
    /// needs one, and the partner of a check-in, check-out, break-out or break-in that has none. Counted punches are the day's punches that count, as the edits leave them, and the ones earlier corrections added.
    /// </summary>
    private static List<string> MissingAfter(List<(NormalizedEventType Type, DateTime At)> punches, DayData data)
    {
        var types = punches.Select(p => p.Type).ToList();

        // A punch never stands alone: a check-in needs a check-out and the other way round, and the same for the break pair, whatever the
        // shift or policy asks. So a type is needed as many times as its partner is there.
        int Count(NormalizedEventType type) => types.Count(t => t == type);
        var partners = new Dictionary<NormalizedEventType, NormalizedEventType>
        {
            [NormalizedEventType.CheckIn] = NormalizedEventType.CheckOut,
            [NormalizedEventType.CheckOut] = NormalizedEventType.CheckIn,
            [NormalizedEventType.BreakOut] = NormalizedEventType.BreakIn,
            [NormalizedEventType.BreakIn] = NormalizedEventType.BreakOut,
        };

        return AttendanceTypes
            .Where(type => Count(type) < Math.Max(data.Needed.GetValueOrDefault(type), Count(partners[type])))
            .Select(DescribeType)
            .ToList();
    }

    /// <summary>The punches that count on the day once the edits are applied: the ones that count now, as the edits leave them, and the added ones.</summary>
    private static List<(NormalizedEventType Type, DateTime At)> PunchesAfter(DayData data, List<AttendanceCorrection> rows)
    {
        var ignored = rows.Where(r => r.Kind == AttendanceCorrectionKind.IgnorePunch).Select(r => r.NormalizedTransactionId!.Value).ToHashSet();
        var retyped = rows.Where(r => r.Kind == AttendanceCorrectionKind.ChangePunchType).ToDictionary(r => r.NormalizedTransactionId!.Value, r => r.CorrectedEventType);

        var deleted = rows.Where(r => r.Kind == AttendanceCorrectionKind.CancelSuppliedPunch).Select(r => r.CancelsCorrectionId!.Value).ToHashSet();

        var punches = new List<(NormalizedEventType Type, DateTime At)>();
        foreach (var item in data.View.Punches.Where(p => p.State is "Counted" or "Changed" or "Added"))
        {
            if (item.CorrectionId is { } correctionId && deleted.Contains(correctionId))
            {
                continue;
            }

            if (item.TransactionId is { } id && data.Punches.TryGetValue(id, out var punch))
            {
                if (!ignored.Contains(id))
                {
                    punches.Add((retyped.TryGetValue(id, out var newType) ? newType : punch.Type, item.At));
                }
            }
            else if (Enum.TryParse<NormalizedEventType>(item.Type, out var addedType))
            {
                punches.Add((addedType, item.At));
            }
        }

        punches.AddRange(rows.Where(r => r.Kind == AttendanceCorrectionKind.SupplyPunch).Select(r => (r.CorrectedEventType, r.ProposedValue)));
        return punches;
    }

    /// <summary>
    /// Gets what is out of order in the punches, in time: after a check-in or a break-in comes a break-out or a check-out, after a break-out a break-in
    /// (a check-out during a break leaves the break-in missing), and a new check-in only after a check-out. Null when they follow that order and the day ends checked out.
    /// </summary>
    private static string? OutOfOrder(List<(NormalizedEventType Type, DateTime At)> punches)
    {
        // Punches at the same minute are taken in the natural order, so a tap pair 08:00 / 08:00 is not judged by the order they were stored in.
        var ordered = punches.OrderBy(p => p.At).ThenBy(p => Array.IndexOf(AttendanceTypes, p.Type)).ToList();
        var previous = default(NormalizedEventType?);
        foreach (var (type, at) in ordered)
        {
            var allowed = previous switch
            {
                null or NormalizedEventType.CheckOut => type == NormalizedEventType.CheckIn,
                NormalizedEventType.CheckIn or NormalizedEventType.BreakIn => type is NormalizedEventType.BreakOut or NormalizedEventType.CheckOut,
                _ => type == NormalizedEventType.BreakIn,
            };
            if (!allowed)
            {
                return $"The punches are out of order: {DescribeType(type)} at {at:HH:mm} can't come {(previous is null ? "first" : $"after {DescribeType(previous.Value)}")}. "
                    + "The order is check-in, break-out, break-in, check-out.";
            }

            previous = type;
        }

        return previous is null or NormalizedEventType.CheckOut ? null : "The punches are out of order: the day must end with a check-out.";
    }

    private static string DescribeType(NormalizedEventType type) => type switch
    {
        NormalizedEventType.CheckIn => "a check-in",
        NormalizedEventType.CheckOut => "a check-out",
        NormalizedEventType.BreakOut => "a break-out",
        _ => "a break-in",
    };

    /// <summary>What happens to a correction the viewer sends for the employee: the steps they hold are taken, and what is left waits.</summary>
    private static string OutcomeOf(Profile employee, ExceptionViewer viewer, CorrectionApprovalWorkflow workflow, DateTime now)
    {
        var probe = ApprovalRules.NewCorrectionApproval(employee.Id, now.Date, viewer.EmployeeId, now, workflow);
        if (ApprovalRules.TakeProposerSteps(probe, employee, viewer, now))
        {
            return DayCorrectionOutcome.AppliedAtOnce;
        }

        return probe.Workflow != ApprovalWorkflow.Manager && probe.HrDecision is null ? DayCorrectionOutcome.AwaitsHr : DayCorrectionOutcome.AwaitsManager;
    }

    private static string Describe(ResolvedShift shift) =>
        $"{shift.StartsAt:HH:mm}–{shift.EndsAt:HH:mm}" + (shift.BreakTime ? $", break {shift.BreakStartTime}–{shift.BreakEndTime}" : string.Empty);

    /// <summary>The viewer's draft of the day, with whether it could be sent now: held to what sending is held to, except for the reason, which a draft may not have yet.</summary>
    private async Task<DayCorrectionDraft?> ReadDraftAsync(DayData data, int employeeId, DateTime day, ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        var draft = await _db.AttendanceCorrectionDrafts
            .AsNoTracking()
            .SingleOrDefaultAsync(d => d.EmployeeId == employeeId && d.AttendanceDate == day && d.SavedById == viewer.EmployeeId, cancellationToken);
        if (draft is null)
        {
            return null;
        }

        IReadOnlyList<DayCorrectionEdit> edits;
        try
        {
            edits = JsonSerializer.Deserialize<List<DayCorrectionEdit>>(draft.EditsJson) ?? [];
        }
        catch (JsonException)
        {
            edits = [];
        }

        string? reason = null;
        if (!data.View.CanCorrect)
        {
            reason = data.View.CannotCorrectReason ?? "This day can't be corrected now.";
        }
        else if (edits.Count == 0)
        {
            reason = "The draft has no change in it.";
        }
        else
        {
            var errors = new Dictionary<string, string>();
            await ValidateEditsAsync(
                new DayCorrectionRequest { EmployeeId = employeeId, Date = day, Edits = edits },
                data,
                day,
                employeeId,
                $"employee:{viewer.EmployeeId}",
                [],
                errors,
                cancellationToken);
            reason = errors.Count == 0 ? null : string.Join(" ", errors.Values);
        }

        return new DayCorrectionDraft
        {
            Justification = draft.Justification ?? string.Empty,
            Edits = edits,
            SavedAt = draft.SavedAt,
            CanSend = reason is null,
            CannotSendReason = reason,
        };
    }

    /// <summary>
    /// Checks the edits as sending holds them: each one real, the day complete and in order afterwards, and no new exception raised. Rows are
    /// filled with the corrections the edits make; the first problem found is added to <paramref name="errors"/>.
    /// </summary>
    private async Task ValidateEditsAsync(
        DayCorrectionRequest request,
        DayData data,
        DateTime day,
        int employeeId,
        string actor,
        List<AttendanceCorrection> rows,
        Dictionary<string, string> errors,
        CancellationToken cancellationToken)
    {
        await BuildRowsAsync(request, data, day, employeeId, actor, rows, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return;
        }

        var after = PunchesAfter(data, rows);
        if (MissingAfter(after, data) is { Count: > 0 } missing)
        {
            errors[EditsKey] = $"The day would still be incomplete: it needs {string.Join(", ", missing)}. Change, add or keep punches so that every one is there.";
        }
        else if (OutOfOrder(after) is { } order)
        {
            errors[EditsKey] = order;
        }
        else if (await NewExceptionsAfterAsync(employeeId, day, rows, cancellationToken) is { } created)
        {
            errors[EditsKey] = created;
        }
    }

    /// <summary>
    /// Says which exceptions the day would raise that it does not have now (or had accepted) if the correction were applied, without
    /// changing anything; null when there is none. A correction that makes the day worse in another way is not sent, but may be kept as a draft.
    /// </summary>
    private async Task<string?> NewExceptionsAfterAsync(int employeeId, DateTime day, List<AttendanceCorrection> rows, CancellationToken cancellationToken)
    {
        var found = await _engine.PreviewExceptionsAsync(employeeId, day, rows, cancellationToken);
        if (found.Count == 0)
        {
            return null;
        }

        // What the day has now (not closed), and what was accepted: neither is new, as the engine's own reconciliation reads them.
        var stored = await _db.AttendanceExceptions
            .AsNoTracking()
            .Where(e => e.EmployeeId == employeeId
                && e.AttendanceDate == day
                && (e.Status != AttendanceExceptionStatus.Closed || e.ResolutionMethod == AttendanceExceptionResolutionMethod.Accepted))
            .ToListAsync(cancellationToken);
        var created = found
            .Where(f => !stored.Any(e => e.TimeScheduleShiftId == f.ShiftId
                && e.ExceptionType == f.Type
                && e.RelatedNormalizedTransactionId == f.RelatedNormalizedTransactionId
                && (e.Status == AttendanceExceptionStatus.Closed || e.MissingEventType == f.MissingEventType)))
            .ToList();
        if (created.Count == 0)
        {
            return null;
        }

        return $"This correction would raise {(created.Count == 1 ? "a new exception" : $"{created.Count} new exceptions")} on the day ({string.Join("; ", created.Select(c => c.Description.TrimEnd('.')))}), "
            + "so it can't be sent. Change it so that it does not, or save it as a draft.";
    }

    private async Task BuildRowsAsync(
        DayCorrectionRequest request,
        DayData data,
        DateTime day,
        int employeeId,
        string actor,
        List<AttendanceCorrection> rows,
        Dictionary<string, string> errors,
        CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var touched = new HashSet<int>();
        var taken = new HashSet<int>();
        var added = new List<(NormalizedEventType Type, DateTime At)>();
        foreach (var (edit, index) in request.Edits.Select((e, i) => (e, i + 1)))
        {
            var label = $"Edit {index}";
            switch (edit.Action)
            {
                case DayCorrectionRequest.Ignore when edit.CorrectionId is { } correctionId:
                    // Deleting a punch that an earlier correction added: a new correction takes it back, the earlier one is not edited.
                    if (!data.Supplied.TryGetValue(correctionId, out var supplied))
                    {
                        problems.Add($"{label}: that is not a punch added to this day by a correction, so it can't be deleted.");
                    }
                    else if (!taken.Add(correctionId))
                    {
                        problems.Add($"{label}: the added punch at {supplied.At:HH:mm} is already deleted by another edit.");
                    }
                    else
                    {
                        rows.Add(new AttendanceCorrection
                        {
                            Kind = AttendanceCorrectionKind.CancelSuppliedPunch,
                            CancelsCorrectionId = correctionId,
                            OriginalEventType = supplied.Type,
                            CorrectedEventType = supplied.Type,
                            ProposedValue = supplied.At,
                            TimeZoneId = supplied.TimeZoneId,
                        });
                    }

                    break;

                case DayCorrectionRequest.Change:
                case DayCorrectionRequest.Ignore:
                    if (edit.TransactionId is not { } id || !data.Punches.TryGetValue(id, out var punch) || !punch.Item.Editable)
                    {
                        problems.Add($"{label}: that punch is not one of this day's that count, so it can't be changed or ignored.");
                    }
                    else if (!touched.Add(id))
                    {
                        problems.Add($"{label}: the punch at {punch.Item.At:HH:mm} is already changed or ignored by another edit.");
                    }
                    else if (edit.Action == DayCorrectionRequest.Ignore)
                    {
                        rows.Add(new AttendanceCorrection
                        {
                            Kind = AttendanceCorrectionKind.IgnorePunch,
                            NormalizedTransactionId = id,
                            OriginalEventType = punch.Type,
                            CorrectedEventType = punch.Type,
                            ProposedValue = punch.Item.At,
                            TimeZoneId = punch.TimeZoneId,
                        });
                    }
                    else if (ParseEventType(edit.EventType, out var newType) is { } typeProblem)
                    {
                        problems.Add($"{label}: {typeProblem}");
                    }
                    else if (newType == punch.Type)
                    {
                        problems.Add($"{label}: the punch at {punch.Item.At:HH:mm} is already a {newType}.");
                    }
                    else
                    {
                        rows.Add(new AttendanceCorrection
                        {
                            Kind = AttendanceCorrectionKind.ChangePunchType,
                            NormalizedTransactionId = id,
                            OriginalEventType = punch.Type,
                            CorrectedEventType = newType,
                            ProposedValue = punch.Item.At,
                            TimeZoneId = punch.TimeZoneId,
                        });
                    }

                    break;

                case DayCorrectionRequest.Add:
                    if (ParseEventType(edit.EventType, out var addType) is { } addProblem)
                    {
                        problems.Add($"{label}: {addProblem}");
                    }
                    else if (edit.At is not { } at)
                    {
                        problems.Add($"{label}: say when the {addType} happened.");
                    }
                    else if (at.Date != day && !(data.View.HasOvernightShift && at.Date == day.AddDays(1)))
                    {
                        problems.Add($"{label}: the time must be on {day:yyyy-MM-dd}, the day being corrected"
                            + (data.View.HasOvernightShift ? ", or on the day after (the shift ends after midnight)." : "."));
                    }
                    else if (added.Contains((addType, at)))
                    {
                        problems.Add($"{label}: the same punch is added twice.");
                    }
                    else
                    {
                        added.Add((addType, at));
                    }

                    break;

                default:
                    problems.Add($"{label}: '{edit.Action}' is not something to do with a punch. Use Change, Ignore or Add.");
                    break;
            }
        }

        // An added punch is placed in the zone of the employee's punches around it, and can't be later than now.
        foreach (var (type, at) in added)
        {
            var unspecified = DateTime.SpecifyKind(at, DateTimeKind.Unspecified);
            var zone = await CorrectionTimeZones.ResolveAsync(_db, _audit, _clock, employeeId, unspecified, actor, cancellationToken);
            var instant = new VendorTimestamp(unspecified, null).ToUtc(zone);
            if (instant is null)
            {
                problems.Add($"The {type} at {at:HH:mm} is not a valid local time.");
            }
            else if (instant > _clock.GetUtcNow())
            {
                problems.Add($"The {type} at {at:HH:mm} is in the future.");
            }
            else
            {
                rows.Add(new AttendanceCorrection
                {
                    Kind = AttendanceCorrectionKind.SupplyPunch,
                    CorrectedEventType = type,
                    ProposedValue = unspecified,
                    TimeZoneId = zone,
                });
            }
        }

        if (problems.Count > 0)
        {
            errors[EditsKey] = string.Join(" ", problems);
        }
    }

    private async Task<DayData?> LoadAsync(int employeeId, DateTime day, ExceptionViewer viewer, CancellationToken cancellationToken)
    {
        var employee = await _db.Profiles.AsNoTracking().Include(p => p.Manager).SingleOrDefaultAsync(p => p.Id == employeeId, cancellationToken);

        // Nothing is read, or audited as read, for a viewer who may not correct this employee's days.
        if (employee is null || !AttendanceExceptionRules.MayCorrectDayOf(employeeId, employee.ManagerId, viewer))
        {
            return null;
        }

        // The punches are a direct read of normalized attendance outside the engine: audited, and saved before the read.
        var onBehalf = employeeId != viewer.EmployeeId;
        _audit.Record(
            AttendanceAuditActions.AttendanceDataRead,
            nameof(NormalizedAttendanceTransaction),
            null,
            $"Punches of employee {employeeId} on {day:yyyy-MM-dd}, for a correction{(onBehalf ? $" on their behalf by employee {viewer.EmployeeId}" : string.Empty)}.",
            $"employee:{viewer.EmployeeId}");
        await _db.SaveChangesAsync(cancellationToken);

        var shifts = (await _schedules.ResolveShiftsInRangeAsync(employeeId, day, day, cancellationToken))
            .Where(r => r.Date.Date == day)
            .SelectMany(r => r.Shifts)
            .OrderBy(s => s.StartsAt)
            .ToList();
        var overnight = shifts.Where(s => s.IsOvernight).ToList();
        var to = overnight.Count == 0 ? day.AddDays(1) : overnight.Max(s => s.EndsAt) + LateWindow;
        if (to < day.AddDays(1))
        {
            to = day.AddDays(1);
        }

        var rows = await _db.NormalizedAttendanceTransactions
            .AsNoTracking()
            .Where(n => n.EmployeeId == employeeId && n.EventTimestampLocal >= day && n.EventTimestampLocal < to)
            .OrderBy(n => n.EventTimestampLocal)
            .ThenBy(n => n.Id)
            .Select(n => new { n.Id, n.NormalizedEventType, n.EventTimestampLocal, n.TimeZoneId, n.DuplicateStatus, n.ProcessingStatus, n.ExceptionStatus })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();

        var applied = await _db.AttendanceCorrections
            .AsNoTracking()
            .Where(c => c.EmployeeId == employeeId
                && c.AttendanceApproval!.Status == AttendanceApprovalStatus.Applied
                && ((c.NormalizedTransactionId != null && ids.Contains(c.NormalizedTransactionId.Value))
                    || (c.Kind == AttendanceCorrectionKind.SupplyPunch && c.ProposedValue >= day && c.ProposedValue < to)))
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var ignored = applied.Where(c => c.Kind == AttendanceCorrectionKind.IgnorePunch).Select(c => c.NormalizedTransactionId!.Value).ToHashSet();
        var changed = applied
            .Where(c => c.Kind == AttendanceCorrectionKind.ChangePunchType)
            .GroupBy(c => c.NormalizedTransactionId!.Value)
            .ToDictionary(g => g.Key, g => g.Last().CorrectedEventType);

        var open = await _db.AttendanceExceptions
            .AsNoTracking()
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == day && e.Status != AttendanceExceptionStatus.Closed)
            .ToListAsync(cancellationToken);
        var pointedAt = open
            .Where(e => e.ExceptionType == AttendanceExceptionType.InvalidSequence && e.RelatedNormalizedTransactionId != null)
            .GroupBy(e => e.RelatedNormalizedTransactionId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var punches = new Dictionary<int, PunchData>();
        var items = new List<DayPunchItem>();
        foreach (var row in rows)
        {
            var type = changed.TryGetValue(row.Id, out var corrected) ? corrected : row.NormalizedEventType;
            var state = ignored.Contains(row.Id)
                ? "Ignored"
                : row.DuplicateStatus != DuplicateStatus.Unique
                    ? "Duplicate"
                    : row.ProcessingStatus == NormalizedTransactionProcessingStatus.Excluded || row.ExceptionStatus == TransactionExceptionStatus.FlaggedUnrecognizedDevice || row.NormalizedEventType == NormalizedEventType.Other
                        ? "NotCounted"
                        : changed.ContainsKey(row.Id)
                            ? "Changed"
                            : "Counted";
            var editable = state is "Counted" or "Changed";
            pointedAt.TryGetValue(row.Id, out var problem);
            var item = new DayPunchItem
            {
                TransactionId = row.Id,
                Type = type.ToString(),
                OriginalType = state == "Changed" ? row.NormalizedEventType.ToString() : null,
                At = row.EventTimestampLocal,
                Source = "Device",
                State = state,
                Editable = editable,
                Problem = editable ? problem?.Description : null,
                SuggestedTypes = editable && problem is not null ? AttendanceExceptionRules.Suggested(problem.SuggestedEventTypes) : Array.Empty<string>(),
            };
            items.Add(item);
            punches[row.Id] = new PunchData(item, type, row.TimeZoneId);
        }

        // A punch an earlier correction added can be deleted by a new one, unless one already took it back.
        var suppliedIds = applied.Where(c => c.Kind == AttendanceCorrectionKind.SupplyPunch).Select(c => c.Id).ToList();
        var cancelledIds = await _db.AttendanceCorrections
            .AsNoTracking()
            .Where(c => c.EmployeeId == employeeId
                && c.AttendanceApproval!.Status == AttendanceApprovalStatus.Applied
                && c.Kind == AttendanceCorrectionKind.CancelSuppliedPunch
                && c.CancelsCorrectionId != null
                && suppliedIds.Contains(c.CancelsCorrectionId.Value))
            .Select(c => c.CancelsCorrectionId!.Value)
            .ToListAsync(cancellationToken);

        var supplied = new Dictionary<int, SuppliedData>();
        foreach (var c in applied.Where(c => c.Kind == AttendanceCorrectionKind.SupplyPunch))
        {
            var taken = cancelledIds.Contains(c.Id);
            items.Add(new DayPunchItem
            {
                CorrectionId = taken ? null : c.Id,
                Type = c.CorrectedEventType.ToString(),
                At = c.ProposedValue,
                Source = "Corrected",
                State = taken ? "Ignored" : "Added",
            });
            if (!taken)
            {
                supplied[c.Id] = new SuppliedData(c.CorrectedEventType, c.ProposedValue, c.TimeZoneId);
            }
        }

        items = items.OrderBy(i => i.At).ThenBy(i => i.TransactionId ?? int.MaxValue).ToList();

        // The exceptions are listed as the employee sees them, whoever is correcting the day.
        var employeeViewer = new ExceptionViewer(employeeId, true, false, false);
        var listed = await _exceptions.ListAsync(new ExceptionFilter(ExceptionStatusFilter.Active, day, day, employeeId, 100), employeeViewer, cancellationToken);

        var pending = listed.Any(e => e.Status == nameof(AttendanceExceptionStatus.PendingCorrection))
            || await _db.AttendanceCorrections.AnyAsync(
                c => c.EmployeeId == employeeId
                    && c.AttendanceDate == day
                    && c.AttendanceApproval!.Status == AttendanceApprovalStatus.Pending,
                cancellationToken);
        var anyOpen = listed.Any(e => e.Status == nameof(AttendanceExceptionStatus.Open));
        var reason = pending
            ? "A correction of this day is already waiting for a decision."
            : !anyOpen
                ? "This day has no exception to correct."
                : null;

        // Every shift needs a check-in and a check-out (a day with no schedule, one); a shift with a break needs the pair of break punches
        // when the policy asks for them, the same rule that makes a shift incomplete when it is calculated.
        var policy = await _policies.ResolveAsync(employeeId, cancellationToken);
        var rules = await _ruleSets.ResolveAsync(policy, cancellationToken);
        var shiftCount = Math.Max(1, shifts.Count);
        var breakCount = shifts.Count(s => s.BreakTime && rules.Raises(RuleFinding.NoBreak, ShiftFacts.For(s, 0, 0)));
        var needed = new Dictionary<NormalizedEventType, int>
        {
            [NormalizedEventType.CheckIn] = shiftCount,
            [NormalizedEventType.BreakOut] = breakCount,
            [NormalizedEventType.BreakIn] = breakCount,
            [NormalizedEventType.CheckOut] = shiftCount,
        };

        var view = new DayCorrectionView
        {
            Date = day,
            EmployeeId = employeeId,
            EmployeeName = $"{employee.FirstName} {employee.LastName}",
            Shifts = shifts.Select(Describe).ToList(),
            HasOvernightShift = overnight.Count > 0,
            RequiredPunches = AttendanceTypes.Where(t => needed[t] > 0).Select(t => t.ToString()).ToList(),
            Punches = items,
            Exceptions = listed,
            IsOnBehalf = onBehalf,
            OnBehalfOutcome = onBehalf ? OutcomeOf(employee, viewer, policy.CorrectionApprovalWorkflow, _clock.GetLocalNow().DateTime) : null,
            CanCorrect = reason is null,
            CannotCorrectReason = reason,
        };
        return new DayData(view, punches, supplied, needed);
    }

    private sealed record PunchData(DayPunchItem Item, NormalizedEventType Type, string TimeZoneId);

    private sealed record SuppliedData(NormalizedEventType Type, DateTime At, string TimeZoneId);

    private sealed record DayData(DayCorrectionView View, Dictionary<int, PunchData> Punches, Dictionary<int, SuppliedData> Supplied, Dictionary<NormalizedEventType, int> Needed);
}
