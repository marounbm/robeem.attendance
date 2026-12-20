using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using robeem.Application.Persistence;
using robeem.Application.Security;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Application.Attendance;

public sealed class AgentShareCredentialResolver : IAgentShareCredentialResolver
{
    private readonly IRobeemDbContext _db;
    private readonly ISecretStore _secrets;

    public AgentShareCredentialResolver(IRobeemDbContext db, ISecretStore secrets)
    {
        _db = db;
        _secrets = secrets;
    }

    public async Task<AgentShareResolution> ResolveAsync(string agentKey, CancellationToken cancellationToken)
    {
        var folders = (await AgentAssignments.LoadAsync(_db, cancellationToken))
            .Where(a => a.AgentKey == agentKey
                && AgentConnectors.DriverOf(a.ConnectorKey, a.Host) == AgentProtocol.FolderDriver
                && ShareRoots.Of(a.Host) is not null
                && a.ConnectionId is not null)
            .ToList();
        if (folders.Count == 0)
        {
            return new AgentShareResolution([]);
        }

        var connectionIds = folders.Select(f => f.ConnectionId!.Value).Distinct().ToList();
        var references = await _db.AttendanceConnections.AsNoTracking()
            .Where(c => connectionIds.Contains(c.Id))
            .Select(c => new { c.Id, c.SecretRef })
            .ToDictionaryAsync(c => c.Id, c => c.SecretRef, cancellationToken);

        var shares = new List<AgentShareSecret>();
        foreach (var folder in folders)
        {
            var reference = references.GetValueOrDefault(folder.ConnectionId!.Value)?.Trim() ?? string.Empty;
            if (reference.Length == 0)
            {
                continue;
            }

            var secret = await _secrets.GetSecretAsync(reference, cancellationToken);
            if (string.IsNullOrWhiteSpace(secret))
            {
                return Refused($"The secret '{reference}' of the folder '{folder.Name}' is not configured on the server. Nothing was changed.");
            }

            if (!TryRead(secret, out var userName, out var password))
            {
                return Refused($"The secret '{reference}' of the folder '{folder.Name}' must be JSON with a \"userName\" and a \"password\". Nothing was changed.");
            }

            shares.Add(new AgentShareSecret(folder.ExternalDeviceId, userName, password));
        }

        return new AgentShareResolution(shares);
    }

    private static AgentShareResolution Refused(string problem) => new([], problem);

    private static bool TryRead(string secret, out string userName, out string password)
    {
        (userName, password) = (string.Empty, string.Empty);
        try
        {
            using var document = JsonDocument.Parse(secret);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String))
            {
                if (property.Name.Equals("userName", StringComparison.OrdinalIgnoreCase))
                {
                    userName = property.Value.GetString()!.Trim();
                }
                else if (property.Name.Equals("password", StringComparison.OrdinalIgnoreCase))
                {
                    password = property.Value.GetString()!;
                }
            }

            return userName.Length > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
