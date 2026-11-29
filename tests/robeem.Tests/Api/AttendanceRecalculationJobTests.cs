using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using robeem.Api.Attendance.Jobs;
using robeem.Application.Attendance;
using robeem.Application.Tenancy;

namespace robeem.Tests.Api;

/// <summary>
/// The nightly recalculation of everything not closed in payroll: it goes on from where each pass stopped until nothing is left, reports what was
/// done, and says when a day failed. The service behind it is a fake; its own logic (closed periods, the engine) is tested with the service.
/// </summary>
public sealed class AttendanceRecalculationJobTests
{
    [Fact]
    public async Task TheJob_CarriesOnFromWhereEachPassStopped_UntilNothingIsLeft_AndSumsWhatWasDone()
    {
        var passes = new List<ReprocessSinceResult>
        {
            Result(new DateTime(2026, 4, 1), examined: 3, changed: 1, closed: 5, next: new DateTime(2026, 4, 10)),
            Result(new DateTime(2026, 4, 10), examined: 2, changed: 2, closed: 1, next: new DateTime(2026, 4, 20)),
            Result(new DateTime(2026, 4, 20), examined: 1, changed: 0, closed: 0, next: null),
        };
        var service = new FakeReprocessing(passes);

        var result = await Job(service, new AttendanceRecalculationOptions { ChunkDays = 7 }).RunForTenantAsync("a", CancellationToken.None);

        // Every pass is asked for everyone (no employee) and at the chunk size; the first from the beginning, the next ones from the date before.
        Assert.Equal([new DateTime(1900, 1, 1), new DateTime(2026, 4, 10), new DateTime(2026, 4, 20)], service.Asked.Select(a => a.From));
        Assert.All(service.Asked, a => Assert.Equal(((int?)null, 7), (a.EmployeeId, a.MaxDays)));
        Assert.Equal((6, false), (result.WorkItems, result.Failed));
        Assert.Contains("6 day(s) calculated again, 3 changed", result.Summary);
        Assert.Contains("5 day(s) in closed pay periods left alone", result.Summary);
    }

    [Fact]
    public async Task TheJob_ADayThatFailed_MakesTheRunFailed_AndAPassThatDoesNotMoveOnIsAStop()
    {
        var stuck = new DateTime(1900, 1, 1);
        var service = new FakeReprocessing([Result(new DateTime(2026, 4, 1), examined: 1, changed: 0, closed: 0, next: stuck, failed: 2)]);

        var result = await Job(service, new AttendanceRecalculationOptions()).RunForTenantAsync("a", CancellationToken.None);

        Assert.Single(service.Asked);
        Assert.True(result.Failed);
        Assert.Equal(3, result.WorkItems);
        Assert.Contains("2 failed", result.Summary);
    }

    [Fact]
    public async Task TheJob_WithNothingHeld_SaysSo()
    {
        var service = new FakeReprocessing([Result(new DateTime(2026, 4, 1), examined: 0, changed: 0, closed: 0, next: null)]);

        var result = await Job(service, new AttendanceRecalculationOptions()).RunForTenantAsync("a", CancellationToken.None);

        Assert.Equal((0, false), (result.WorkItems, result.Failed));
        Assert.Contains("nothing to calculate", result.Summary);
    }

    [Fact]
    public void TheJob_FollowsItsOptions_AndRunsNightlyAfterTheOtherChecks()
    {
        var defaults = Job(new FakeReprocessing([]), new AttendanceRecalculationOptions());
        var off = Job(new FakeReprocessing([]), new AttendanceRecalculationOptions { Enabled = false, Cron = "0 6 * * *" });

        Assert.True(defaults.Enabled);
        Assert.Equal("0 5 * * *", defaults.Schedule.Cron);
        Assert.False(off.Enabled);
        Assert.Equal("0 6 * * *", off.Schedule.Cron);
        Assert.Equal("attendance-recalculation", defaults.Name);
        Assert.Equal(1, new AttendanceRecalculationOptions { ChunkDays = 0 }.EffectiveChunkDays);
    }

    private static ReprocessSinceResult Result(DateTime from, int examined, int changed, int closed, DateTime? next, int failed = 0) =>
        new(from, new DateTime(2026, 5, 1), examined, changed, 0, 0, 0, 0, 0, failed, closed, next);

    private static AttendanceRecalculationJob Job(FakeReprocessing service, AttendanceRecalculationOptions options) =>
        new(new FakeScopes(service), Options.Create(options));

    private sealed class FakeReprocessing(List<ReprocessSinceResult> passes) : IAttendanceReprocessingService
    {
        public List<(DateTime From, int? EmployeeId, int MaxDays)> Asked { get; } = [];

        public Task<ReprocessSinceResult> ReprocessSinceAsync(DateTime from, int? employeeId, int maxDays, CancellationToken cancellationToken)
        {
            Asked.Add((from, employeeId, maxDays));
            return Task.FromResult(passes[Math.Min(Asked.Count, passes.Count) - 1]);
        }

        public Task<ReprocessSinceResult> ReprocessRangeAsync(DateTime from, DateTime to, int? employeeId, int maxDays, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeScopes(IAttendanceReprocessingService service) : ITenantScopeFactory
    {
        public AsyncServiceScope CreateScope(string tenantId) =>
            new ServiceCollection().AddSingleton(service).BuildServiceProvider().CreateAsyncScope();
    }
}
