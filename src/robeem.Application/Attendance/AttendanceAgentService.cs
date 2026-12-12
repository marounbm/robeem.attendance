using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using robeem.Application.Common;
using robeem.Application.Persistence;
using robeem.Application.Security;
using robeem.Contracts.Attendance.Agent;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class AttendanceAgentService : IAttendanceAgentService
{
    private readonly IRobeemDbContext _db;
    private readonly IAttendanceAuditTrail _audit;
    private readonly ICurrentUser _user;
    private readonly TimeProvider _clock;
    private readonly ILogger<AttendanceAgentService> _logger;

    public AttendanceAgentService(IRobeemDbContext db, IAttendanceAuditTrail audit, ICurrentUser user, TimeProvider clock, ILogger<AttendanceAgentService> logger)
    {
        _db = db;
        _audit = audit;
        _user = user;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken)
    {
        var agents = await _db.AttendanceAgents.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        var counts = await DeviceCountsAsync(cancellationToken);
        return agents.Select(a => ToItem(a, counts.GetValueOrDefault(a.AgentKey))).ToList();
    }

    public async Task<AgentItem?> GetAsync(int id, CancellationToken cancellationToken)
    {
        var agent = await _db.AttendanceAgents.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (agent is null)
        {
            return null;
        }

        var counts = await DeviceCountsAsync(cancellationToken);
        return ToItem(agent, counts.GetValueOrDefault(agent.AgentKey));
    }

    public async Task<SaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken)
    {
        var name = (input.Name ?? string.Empty).Trim();
        var error = await ValidateNameAsync(name, null, cancellationToken);
        if (error is not null)
        {
            return SaveResult.Invalid(nameof(AgentInput.Name), error);
        }

        var (key, _) = AgentTokens.Create();
        var agent = new AttendanceAgent { Name = name, AgentKey = key, IsActive = input.IsActive };
        _db.AttendanceAgents.Add(agent);
        await _db.SaveChangesAsync(cancellationToken);

        _audit.Record(AttendanceAuditActions.AgentChanged, nameof(AttendanceAgent), agent.Id, $"Agent '{agent.Name}' ({agent.AgentKey}) created.");
        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(agent.Id);
    }

    public async Task<SaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken)
    {
        var agent = await _db.AttendanceAgents.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (agent is null)
        {
            return SaveResult.Missing();
        }

        var name = (input.Name ?? string.Empty).Trim();
        var error = await ValidateNameAsync(name, agent.Id, cancellationToken);
        if (error is not null)
        {
            return SaveResult.Invalid(nameof(AgentInput.Name), error);
        }

        _audit.Record(
            AttendanceAuditActions.AgentChanged,
            nameof(AttendanceAgent),
            agent.Id,
            $"Agent changed. Before: '{agent.Name}', {(agent.IsActive ? "active" : "switched off")}. After: '{name}', {(input.IsActive ? "active" : "switched off")}.");
        agent.Name = name;
        agent.IsActive = input.IsActive;
        await _db.SaveChangesAsync(cancellationToken);
        return SaveResult.Success(agent.Id);
    }

    public async Task<AgentCredentials?> IssueTokenAsync(int id, CancellationToken cancellationToken)
    {
        var agent = await _db.AttendanceAgents.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (agent is null)
        {
            return null;
        }

        var token = AgentTokens.CreateFor(agent.AgentKey);
        agent.TokenHash = AgentTokens.Hash(token);
        agent.TokenIssuedAt = _clock.GetLocalNow().DateTime;

        // The entry says a token was issued; the token is in no entry and no column.
        _audit.Record(AttendanceAuditActions.AgentChanged, nameof(AttendanceAgent), agent.Id, $"A new token was issued to agent '{agent.Name}'; the previous one no longer works.");
        await _db.SaveChangesAsync(cancellationToken);
        return new AgentCredentials(agent.Id, agent.Name, agent.AgentKey, token);
    }

    public async Task<AgentSyncRequestResult> RequestSyncAsync(int id, CancellationToken cancellationToken)
    {
        var agent = await _db.AttendanceAgents.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (agent is null)
        {
            return new AgentSyncRequestResult(AgentSyncOutcome.NotFound);
        }

        var now = _clock.GetLocalNow().DateTime;
        if (!agent.IsActive)
        {
            return new AgentSyncRequestResult(AgentSyncOutcome.Refused, "The agent is switched off.");
        }

        if (!IsOnline(agent, now))
        {
            return new AgentSyncRequestResult(AgentSyncOutcome.Refused, "The agent is not online: it cannot hear the request. Check that its computer is on and can reach the internet.");
        }

        if (agent.SyncRequestId > agent.SyncCompletedId)
        {
            return new AgentSyncRequestResult(AgentSyncOutcome.Refused, "A sync is already waiting for the agent.");
        }

        var by = await RequesterNameAsync(cancellationToken);
        agent.SyncRequestId++;
        agent.SyncRequestedAt = now;
        agent.SyncRequestedBy = Truncate(by, 255);

        _audit.Record(AttendanceAuditActions.AgentChanged, nameof(AttendanceAgent), agent.Id, $"Sync now {agent.SyncRequestId} requested for agent '{agent.Name}' by {by}.");
        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Sync now {RequestId} requested for agent {Agent} ({AgentKey}) by {By}.", agent.SyncRequestId, agent.Name, agent.AgentKey, by);
        return new AgentSyncRequestResult(AgentSyncOutcome.Requested);
    }

    internal static bool IsOnline(AttendanceAgent agent, DateTime now) =>
        agent.IsActive && agent.LastSeenAt is { } seen && now - seen <= AgentDefaults.OnlineWindow;

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    private async Task<string> RequesterNameAsync(CancellationToken cancellationToken)
    {
        if (_user.EmployeeId is { } employeeId)
        {
            var name = await _db.Profiles.AsNoTracking().Where(p => p.Id == employeeId).Select(p => p.Title).SingleOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return _user.Actor;
    }

    private AgentItem ToItem(AttendanceAgent agent, int deviceCount)
    {
        var online = IsOnline(agent, _clock.GetLocalNow().DateTime);
        return new AgentItem
        {
            Id = agent.Id,
            Name = agent.Name,
            AgentKey = agent.AgentKey,
            IsActive = agent.IsActive,
            Online = online,
            LastSeenAt = agent.LastSeenAt,
            AgentVersion = agent.AgentVersion,
            MachineName = agent.MachineName,
            Platform = agent.Platform,
            NextExtractionAt = online ? agent.NextExtractionAt : null,
            DeviceCount = deviceCount,
            TokenIssuedAt = agent.TokenIssuedAt,
            SyncPending = agent.SyncRequestId > agent.SyncCompletedId,
            SyncRequestedAt = agent.SyncRequestId > 0 ? agent.SyncRequestedAt : null,
            SyncRequestedBy = agent.SyncRequestedBy,
            LastSyncAt = agent.SyncCompletedAt,
            LastSyncSummary = agent.SyncSummary,
        };
    }

    private async Task<string?> ValidateNameAsync(string name, int? existingId, CancellationToken cancellationToken)
    {
        if (name.Length is 0 or > 255)
        {
            return "A name is required (at most 255 characters).";
        }

        return await _db.AttendanceAgents.AnyAsync(a => a.Name == name && a.Id != existingId, cancellationToken)
            ? "Another agent has this name."
            : null;
    }

    private async Task<Dictionary<string, int>> DeviceCountsAsync(CancellationToken cancellationToken)
    {
        var assignments = await AgentAssignments.LoadAsync(_db, cancellationToken);
        return assignments
            .GroupBy(a => a.AgentKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    }
}
