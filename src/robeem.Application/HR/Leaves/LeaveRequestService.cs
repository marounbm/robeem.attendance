using Microsoft.EntityFrameworkCore;
using robeem.Application.Common;
using robeem.Application.Persistence;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Application.HR.Leaves;

/// <summary>
/// Requests for a leave (see <see cref="ILeaveRequestService"/>). HR must not depend on Attendance, so deciding adds the leave through
/// <see cref="ILeaveService"/>, which tells whoever works from absences. Lists are paged on the server (CLAUDE.md §2.9).
/// </summary>
public sealed class LeaveRequestService : ILeaveRequestService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;
    private const int NoteMaxLength = 500;

    private readonly IRobeemDbContext _db;
    private readonly ILeaveService _leaves;

    public LeaveRequestService(IRobeemDbContext db, ILeaveService leaves)
    {
        _db = db;
        _leaves = leaves;
    }

    public Task<SaveResult> RequestAsync(int employeeId, LeaveInput input, CancellationToken cancellationToken) =>
        AddRequestAsync(employeeId, input, null, cancellationToken);

    public async Task<SaveResult> RequestOnBehalfAsync(LeaveApprover applicant, int employeeId, LeaveInput input, CancellationToken cancellationToken)
    {
        var field = nameof(LeaveInput.EmployeeId);
        if (applicant.EmployeeId == employeeId)
        {
            return SaveResult.Invalid(field, "This is for someone else's leave: ask for your own on My leaves.");
        }

        var employee = await _db.Profiles.AsNoTracking()
            .Where(p => p.Id == employeeId)
            .Select(p => new { p.IsActive, p.ManagerId })
            .SingleOrDefaultAsync(cancellationToken);
        if (employee is null || !employee.IsActive)
        {
            return SaveResult.Invalid(field, "Choose an active employee.");
        }

        if (!applicant.IsHr && !(applicant.IsManager && employee.ManagerId == applicant.EmployeeId))
        {
            return SaveResult.Invalid(field, "You can apply for a leave only for your direct reports.");
        }

        // The applicant holds the approval step, so the request is decided as it is made. It is checked first as any request is, so a leave that
        // is not valid leaves nothing behind.
        var added = await AddRequestAsync(employeeId, input, await NameOfAsync(applicant, cancellationToken), cancellationToken);
        if (!added.Succeeded)
        {
            return added;
        }

        var decided = await DecideAsync(added.Id!.Value, applicant, new LeaveRequestDecision { Approved = true, Note = "Applied on the employee's behalf." }, cancellationToken);
        if (!decided.Succeeded)
        {
            // Not added after all (a leave was saved in between): the request is not left waiting for someone who never asked for it.
            _db.LeaveRequests.Remove(await _db.LeaveRequests.SingleAsync(r => r.Id == added.Id, cancellationToken));
            await _db.SaveChangesAsync(cancellationToken);
            return SaveResult.Invalid(nameof(LeaveInput.StartDate), string.Join(" ", decided.Errors.Values));
        }

        return added;
    }

    public async Task<IReadOnlyList<EmployeeLookupItem>> ListApplicantsAsync(LeaveApprover applicant, string? search, CancellationToken cancellationToken)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim().ToLowerInvariant();
        if (term is null && applicant.IsHr)
        {
            return [];
        }

        var found = Applicants(applicant);
        if (term is not null)
        {
            // PostgreSQL compares text case-sensitively; lower-case both sides so search is not.
            found = found.Where(p => p.EmployeeNumber.ToLower().Contains(term) || p.FirstName.ToLower().Contains(term) || p.LastName.ToLower().Contains(term));
        }

        var rows = await found.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ThenBy(p => p.Id).Take(20)
            .Select(p => new { p.Id, p.EmployeeNumber, p.FirstName, p.LastName })
            .ToListAsync(cancellationToken);
        return rows.Select(p => new EmployeeLookupItem { Id = p.Id, EmployeeNumber = p.EmployeeNumber, Name = $"{p.FirstName} {p.LastName}".Trim() }).ToList();
    }

    public async Task<EmployeeLookupItem?> GetApplicantAsync(LeaveApprover applicant, int employeeId, CancellationToken cancellationToken)
    {
        var p = await Applicants(applicant)
            .Where(x => x.Id == employeeId)
            .Select(x => new { x.Id, x.EmployeeNumber, x.FirstName, x.LastName })
            .SingleOrDefaultAsync(cancellationToken);
        return p is null ? null : new EmployeeLookupItem { Id = p.Id, EmployeeNumber = p.EmployeeNumber, Name = $"{p.FirstName} {p.LastName}".Trim() };
    }

    public Task<PagedResult<LeaveRequestItem>> ListMineAsync(int employeeId, int page, int pageSize, CancellationToken cancellationToken) =>
        PageAsync(_db.LeaveRequests.AsNoTracking().Where(r => r.EmployeeId == employeeId), newestFirst: true, page, pageSize, cancellationToken);

    public Task<PagedResult<LeaveRequestItem>> ListPendingAsync(LeaveApprover approver, int page, int pageSize, CancellationToken cancellationToken)
    {
        var pending = _db.LeaveRequests.AsNoTracking().Where(r => r.Status == LeaveRequestStatus.Pending && r.EmployeeId != approver.EmployeeId);
        if (!approver.IsHr)
        {
            // A manager decides their direct reports'; with neither role there is nothing to decide.
            pending = approver.IsManager ? pending.Where(r => r.Employee!.ManagerId == approver.EmployeeId) : pending.Where(r => false);
        }

        return PageAsync(pending, newestFirst: false, page, pageSize, cancellationToken);
    }

    public async Task<SaveResult> DecideAsync(int requestId, LeaveApprover approver, LeaveRequestDecision decision, CancellationToken cancellationToken)
    {
        var request = await _db.LeaveRequests.Include(r => r.Employee).SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null)
        {
            return SaveResult.Missing();
        }

        var field = nameof(LeaveRequestDecision.Approved);
        if (request.Status != LeaveRequestStatus.Pending)
        {
            return SaveResult.Invalid(field, "This request was already decided.");
        }

        if (approver.EmployeeId == request.EmployeeId)
        {
            return SaveResult.Invalid(field, "You can't decide your own request.");
        }

        var mayDecide = approver.IsHr || (approver.IsManager && request.Employee!.ManagerId == approver.EmployeeId);
        if (!mayDecide)
        {
            return SaveResult.Invalid(field, "Only the employee's manager, or HR, can decide this request.");
        }

        var note = string.IsNullOrWhiteSpace(decision.Note) ? null : decision.Note.Trim();
        if (note is not null && note.Length > NoteMaxLength)
        {
            return SaveResult.Invalid(nameof(LeaveRequestDecision.Note), $"The note can be at most {NoteMaxLength} characters.");
        }

        if (!decision.Approved && note is null)
        {
            return SaveResult.Invalid(nameof(LeaveRequestDecision.Note), "Say why the request is rejected.");
        }

        if (decision.Approved)
        {
            var added = await _leaves.CreateAsync(
                new LeaveInput
                {
                    EmployeeId = request.EmployeeId,
                    LeaveType = request.LeaveType.ToString(),
                    StartDate = request.StartDate,
                    EndDate = request.EndDate,
                    IsPartDay = request.IsPartDay,
                    StartTime = request.StartTime,
                    EndTime = request.EndTime,
                    Notes = request.Notes,
                },
                cancellationToken);
            if (!added.Succeeded)
            {
                return SaveResult.Invalid(field, $"The leave can't be added: {string.Join(" ", added.Errors.Values)}");
            }

            request.LeaveId = added.Id;
        }

        request.Status = decision.Approved ? LeaveRequestStatus.Approved : LeaveRequestStatus.Rejected;
        request.DecidedById = approver.EmployeeId > 0 ? approver.EmployeeId : null;
        request.DecidedByName = await NameOfAsync(approver, cancellationToken);
        request.DecidedOn = DateTime.Now;
        request.DecisionNote = note;
        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(request.Id);
    }

    private static async Task<PagedResult<LeaveRequestItem>> PageAsync(IQueryable<LeaveRequest> requests, bool newestFirst, int page, int pageSize, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(pageSize <= 0 ? DefaultPageSize : pageSize, 1, MaxPageSize);

        // The total is counted with the same filters as the page; a page past the end is answered with the last page.
        var total = await requests.CountAsync(cancellationToken);
        var current = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));

        // The id is unique, so the order is total and pages never overlap.
        var ordered = newestFirst ? requests.OrderByDescending(r => r.Id) : requests.OrderBy(r => r.Id);
        var rows = await ordered
            .Skip((current - 1) * size)
            .Take(size)
            .Select(r => new
            {
                r.Id,
                r.EmployeeId,
                r.Employee!.EmployeeNumber,
                r.Employee.FirstName,
                r.Employee.LastName,
                r.LeaveType,
                r.StartDate,
                r.EndDate,
                r.IsPartDay,
                r.StartTime,
                r.EndTime,
                r.Notes,
                r.RequestedByName,
                r.Status,
                r.CreatedOn,
                r.DecidedByName,
                r.DecidedOn,
                r.DecisionNote,
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<LeaveRequestItem>
        {
            Items = rows.Select(r => new LeaveRequestItem
            {
                Id = r.Id,
                EmployeeId = r.EmployeeId,
                EmployeeNumber = r.EmployeeNumber,
                EmployeeName = $"{r.FirstName} {r.LastName}".Trim(),
                LeaveType = r.LeaveType.ToString(),
                StartDate = r.StartDate.Date,
                EndDate = r.EndDate.Date,
                IsPartDay = r.IsPartDay,
                StartTime = r.StartTime,
                EndTime = r.EndTime,
                Notes = r.Notes,
                RequestedByName = r.RequestedByName,
                Status = r.Status.ToString(),
                RequestedOn = r.CreatedOn,
                DecidedByName = r.DecidedByName,
                DecidedOn = r.DecidedOn,
                DecisionNote = r.DecisionNote,
            }).ToList(),
            Total = total,
            Page = current,
            PageSize = size,
        };
    }

    private async Task<SaveResult> AddRequestAsync(int employeeId, LeaveInput input, string? requestedByName, CancellationToken cancellationToken)
    {
        // Whoever the leave is for is set here, whatever the input says.
        input.EmployeeId = employeeId;
        var (errors, leave) = await _leaves.PrepareAsync(input, cancellationToken);
        if (errors.Count > 0)
        {
            return SaveResult.Invalid(errors);
        }

        var waiting = await _db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.Status == LeaveRequestStatus.Pending && r.StartDate <= leave.EndDate && r.EndDate >= leave.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (waiting is not null)
        {
            return SaveResult.Invalid(nameof(LeaveInput.StartDate), $"A request for these days is already waiting for a decision ({waiting.Title}).");
        }

        var request = new LeaveRequest
        {
            EmployeeId = employeeId,
            LeaveType = leave.LeaveType,
            StartDate = leave.StartDate,
            EndDate = leave.EndDate,
            IsPartDay = leave.IsPartDay,
            StartTime = leave.StartTime,
            EndTime = leave.EndTime,
            Notes = leave.Notes,
            RequestedByName = requestedByName,
            Status = LeaveRequestStatus.Pending,
        };
        _db.LeaveRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(request.Id);
    }

    /// <summary>The employees the applicant may apply for: active ones, never themselves; a manager's direct reports, and HR's everyone.</summary>
    private IQueryable<Profile> Applicants(LeaveApprover applicant)
    {
        var employees = _db.Profiles.AsNoTracking().Where(p => p.IsActive && p.Id != applicant.EmployeeId);
        return applicant.IsHr ? employees : applicant.IsManager ? employees.Where(p => p.ManagerId == applicant.EmployeeId) : employees.Where(p => false);
    }

    /// <summary>The name to record for whoever acts: their own, or "HR" for HR with no employee of their own.</summary>
    private async Task<string?> NameOfAsync(LeaveApprover who, CancellationToken cancellationToken) =>
        who.EmployeeId > 0
            ? await _db.Profiles.AsNoTracking().Where(p => p.Id == who.EmployeeId).Select(p => p.FirstName + " " + p.LastName).SingleOrDefaultAsync(cancellationToken)
            : "HR";
}
