using Microsoft.EntityFrameworkCore;
using robeem.Application.Persistence;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Leaves;
using robeem.DataModel;

namespace robeem.Application.HR.Leaves;

/// <summary>
/// Leave balances for a working year (January to December). The allowance is the employee's <see cref="Profile.AnnualLeaveDays"/>; only leaves of type
/// Annual are taken from it, the other types are shown beside it. Days are counted as working days: a day the employee's roster has no shift on
/// (their day off) and a public holiday are not leave. An employee with no roster to read (paid by the hour, not on a schedule, or on a schedule
/// with no shifts) has every day counted except public holidays. The list is paged on the server (CLAUDE.md §2.9).
/// </summary>
public sealed class LeaveBalanceService : ILeaveBalanceService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;

    private readonly IRobeemDbContext _db;

    public LeaveBalanceService(IRobeemDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<LeaveBalanceItem>> ListAsync(LeaveBalanceFilter filter, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(filter.PageSize <= 0 ? DefaultPageSize : filter.PageSize, 1, MaxPageSize);
        var year = ValidYear(filter.Year);
        var profiles = _db.Profiles.AsNoTracking();

        if (!filter.IncludeInactive)
        {
            profiles = profiles.Where(p => p.IsActive);
        }

        if (filter.ManagerId is { } managerId)
        {
            profiles = profiles.Where(p => p.ManagerId == managerId);
        }

        if (filter.EmployeeId is { } employeeId)
        {
            profiles = profiles.Where(p => p.Id == employeeId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // PostgreSQL compares text case-sensitively; lower-case both sides so search is not.
            var term = filter.Search.Trim().ToLowerInvariant();
            profiles = profiles.Where(p =>
                p.EmployeeNumber.ToLower().Contains(term)
                || p.FirstName.ToLower().Contains(term)
                || p.LastName.ToLower().Contains(term));
        }

        // The total is counted with the same filters as the page; a page past the end is answered with the last page.
        var total = await profiles.CountAsync(cancellationToken);
        var current = Math.Clamp(filter.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));

        // The id is unique, so the order is total and pages never overlap.
        var employees = await profiles
            .OrderBy(p => p.FirstName)
            .ThenBy(p => p.LastName)
            .ThenBy(p => p.Id)
            .Skip((current - 1) * size)
            .Take(size)
            .Select(p => new EmployeeRow(p.Id, p.EmployeeNumber, p.FirstName, p.LastName, p.Department, p.IsActive, p.AnnualLeaveDays, p.PayBasis))
            .ToListAsync(cancellationToken);

        return new PagedResult<LeaveBalanceItem>
        {
            Items = await BalancesAsync(employees, year, cancellationToken),
            Total = total,
            Page = current,
            PageSize = size,
        };
    }

    public async Task<LeaveBalanceItem?> GetAsync(int employeeId, int year, CancellationToken cancellationToken)
    {
        var employee = await _db.Profiles.AsNoTracking()
            .Where(p => p.Id == employeeId)
            .Select(p => new EmployeeRow(p.Id, p.EmployeeNumber, p.FirstName, p.LastName, p.Department, p.IsActive, p.AnnualLeaveDays, p.PayBasis))
            .SingleOrDefaultAsync(cancellationToken);
        return employee is null ? null : (await BalancesAsync([employee], ValidYear(year), cancellationToken))[0];
    }

    private static int ValidYear(int year) => year is > 0 and < 10000 ? year : DateTime.Today.Year;

    private async Task<List<LeaveBalanceItem>> BalancesAsync(List<EmployeeRow> employees, int year, CancellationToken cancellationToken)
    {
        if (employees.Count == 0)
        {
            return [];
        }

        var first = new DateTime(year, 1, 1);
        var last = new DateTime(year, 12, 31);
        var ids = employees.Select(e => e.Id).ToList();

        var leaves = await _db.EmployeeLeaves.AsNoTracking()
            .Where(l => ids.Contains(l.EmployeeId) && l.StartDate <= last && l.EndDate >= first)
            .ToListAsync(cancellationToken);
        var holidays = (await _db.PublicHolidays.AsNoTracking()
                .Where(h => h.Date >= first && h.Date <= last)
                .Select(h => h.Date)
                .ToListAsync(cancellationToken))
            .Select(d => d.Date)
            .ToHashSet();
        var rosters = await RostersAsync(employees, ids, cancellationToken);

        return employees.Select(e =>
        {
            rosters.TryGetValue(e.Id, out var roster);
            bool IsWorkingDay(DateTime day) => !holidays.Contains(day.Date) && (roster is null || roster.Works(day));

            decimal annual = 0;
            decimal other = 0;
            foreach (var leave in leaves.Where(l => l.EmployeeId == e.Id))
            {
                var days = LeaveBalanceCalculator.DaysIn(leave, year, IsWorkingDay);
                if (leave.LeaveType == LeaveType.Annual)
                {
                    annual += days;
                }
                else
                {
                    other += days;
                }
            }

            return new LeaveBalanceItem
            {
                EmployeeId = e.Id,
                EmployeeNumber = e.EmployeeNumber,
                EmployeeName = $"{e.FirstName} {e.LastName}".Trim(),
                Department = e.Department,
                IsActive = e.IsActive,
                Year = year,
                AllowedDays = e.AnnualLeaveDays,
                TakenDays = annual,
                RemainingDays = e.AnnualLeaveDays is { } allowed ? allowed - annual : null,
                OtherLeaveDays = other,
            };
        }).ToList();
    }

    /// <summary>The working days of each employee whose roster can be read: the cycle days their schedule has a shift on, for their team and the all-inclusive one.</summary>
    private async Task<Dictionary<int, Roster>> RostersAsync(List<EmployeeRow> employees, List<int> ids, CancellationToken cancellationToken)
    {
        var hourly = employees.Where(e => e.PayBasis == PayBasis.Hourly).Select(e => e.Id).ToHashSet();
        var assignments = await _db.TimeScheduleEmployees.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.TimeScheduleId, a.TeamId })
            .ToListAsync(cancellationToken);
        var scheduleIds = assignments.Select(a => a.TimeScheduleId).Distinct().ToList();
        if (scheduleIds.Count == 0)
        {
            return [];
        }

        var schedules = await _db.TimeSchedules.AsNoTracking().Where(s => scheduleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var allInclusive = (await _db.TimeScheduleTeams.AsNoTracking()
                .Where(t => scheduleIds.Contains(t.TimeScheduleId) && t.AllInclusive)
                .Select(t => t.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var lines = await _db.TimeScheduleLines.AsNoTracking()
            .Where(l => scheduleIds.Contains(l.TimeScheduleId))
            .Select(l => new { l.TimeScheduleId, l.TeamId, l.CycleDay })
            .ToListAsync(cancellationToken);

        var rosters = new Dictionary<int, Roster>();
        foreach (var a in assignments.Where(a => !hourly.Contains(a.EmployeeId)))
        {
            var cycleDays = lines
                .Where(l => l.TimeScheduleId == a.TimeScheduleId && (l.TeamId == a.TeamId || allInclusive.Contains(l.TeamId)))
                .Select(l => l.CycleDay)
                .ToHashSet();

            // No shift on any day (an on-demand schedule): there is no roster to tell a day off from a working day.
            if (cycleDays.Count > 0)
            {
                rosters[a.EmployeeId] = new Roster(schedules[a.TimeScheduleId], cycleDays);
            }
        }

        return rosters;
    }

    private sealed record EmployeeRow(int Id, string EmployeeNumber, string FirstName, string LastName, string? Department, bool IsActive, decimal? AnnualLeaveDays, PayBasis PayBasis);

    private sealed record Roster(TimeSchedule Schedule, HashSet<int> WorkingCycleDays)
    {
        public bool Works(DateTime day) => WorkingCycleDays.Contains(Schedule.GetCycleDay(day.Date));
    }
}
