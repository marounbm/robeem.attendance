using Microsoft.Extensions.Options;
using robeem.Application.Attendance;
using robeem.Application.Tenancy;

namespace robeem.Api.Attendance.Jobs;

/// <summary>
/// The nightly recalculation of everything payroll has not closed: every day that already holds a record, a day summary or an exception, from each
/// tenant's start date to today, goes through the processing engine again. It is what makes a changed policy, rule, holiday or leave reach the days
/// that are still open without anybody pressing Calculate again. The engine writes a new version only for a day that comes out different, and days in
/// a closed pay period (the company's or the employee's) are never touched. The logic is <see cref="IAttendanceReprocessingService"/>; the job decides
/// when, and carries on from where each pass stopped until nothing is left.
/// </summary>
public sealed class AttendanceRecalculationJob : IScheduledJob
{
    // Before the start of any real attendance: the service starts at the tenant's start date when it is later.
    private static readonly DateTime Beginning = new(1900, 1, 1);

    private readonly ITenantScopeFactory _tenantScopes;
    private readonly AttendanceRecalculationOptions _options;

    public AttendanceRecalculationJob(ITenantScopeFactory tenantScopes, IOptions<AttendanceRecalculationOptions> options)
    {
        _tenantScopes = tenantScopes;
        _options = options.Value;
    }

    public string Name => "attendance-recalculation";

    public string DisplayName => "Recalculation: all days not closed in payroll";

    public string Description => "Calculates again every day from the start date to today that has a record, a day summary or an exception, so that a changed policy, rule, holiday or leave reaches the days still open. A day comes out the same unless something changed; days in a closed pay period are left alone.";

    public bool Enabled => _options.Enabled;

    public JobSchedule Schedule => JobSchedule.OnCron(_options.Cron);

    public async Task<JobRunResult> RunForTenantAsync(string tenantId, CancellationToken cancellationToken)
    {
        await using var scope = _tenantScopes.CreateScope(tenantId);
        var service = scope.ServiceProvider.GetRequiredService<IAttendanceReprocessingService>();

        // Each pass does at most one chunk and says where the next starts; the run goes on until a pass does everything left.
        int examined = 0, changed = 0, failed = 0, closed = 0, passes = 0;
        var from = Beginning;
        DateTime? first = null;
        DateTime? last = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pass = await service.ReprocessSinceAsync(from, null, _options.EffectiveChunkDays, cancellationToken);
            passes++;
            first ??= pass.From;
            last = pass.To;
            examined += pass.DaysExamined;
            changed += pass.DaysChanged;
            failed += pass.DaysFailed;

            // The first pass starts at the beginning, so it sees every day held and its count of days in closed periods is the whole count.
            closed = passes == 1 ? pass.DaysInClosedPeriods : closed;

            // A pass always finishes the date it is on, so the next date is later: a date that is not is a stop, never an endless run.
            if (pass.NextFrom is not { } next || next.Date <= from.Date)
            {
                break;
            }

            from = next;
        }

        if (examined == 0 && failed == 0 && closed == 0)
        {
            return new JobRunResult(0, "No attendance is held yet: nothing to calculate again.");
        }

        var summary = $"{first:yyyy-MM-dd} to {last:yyyy-MM-dd}: {examined} day(s) calculated again, {changed} changed"
            + (failed > 0 ? $", {failed} failed (tried again next time)" : string.Empty)
            + (closed > 0 ? $"; {closed} day(s) in closed pay periods left alone" : string.Empty)
            + ".";
        return new JobRunResult(examined + failed, summary, failed > 0);
    }
}
