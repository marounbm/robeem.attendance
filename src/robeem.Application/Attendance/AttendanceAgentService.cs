using Microsoft.EntityFrameworkCore;
using robeem.Application.Common;
using robeem.Application.Persistence;
using robeem.Contracts.Attendance.Agent;
using robeem.DataModel;

namespace robeem.Application.Attendance;

public sealed class AttendanceAgentService : IAttendanceAgentService
{
    private readonly IRobeemDbContext _db;
    private readonly IAttendanceAuditTrail _audit;
    private readonly TimeProvider _clock;

    public AttendanceAgentService(IRobeemDbContext db, IAttendanceAuditTrail audit, TimeProvider clock)
    {
        _db = db;
        _audit = audit;
        _clock = clock;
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

    internal static bool IsOnline(AttendanceAgent agent, DateTime now) =>
        agent.IsActive && agent.LastSeenAt is { } seen && now - seen <= AgentDefaults.OnlineWindow;

    private AgentItem ToItem(AttendanceAgent agent, int deviceCount) => new()
    {
        Id = agent.Id,
        Name = agent.Name,
        AgentKey = agent.AgentKey,
        IsActive = agent.IsActive,
        Online = IsOnline(agent, _clock.GetLocalNow().DateTime),
        LastSeenAt = agent.LastSeenAt,
        AgentVersion = agent.AgentVersion,
        MachineName = agent.MachineName,
        DeviceCount = deviceCount,
        TokenIssuedAt = agent.TokenIssuedAt,
    };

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
