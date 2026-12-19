using System.Text.Json;

namespace robeem.Agent.Sync;

/// <summary>
/// The share sign-ins the platform put in this agent's sealed configuration (<c>agent.bin</c>, section <c>Shares</c>, keyed by the folder's
/// device id). They are read from that file alone: nothing a person can edit on this computer, such as <c>devices.local.json</c>, can add or
/// change one. To change a sign-in, a new configuration is downloaded from the platform and the file is replaced.
/// </summary>
public sealed class ShareCredentialSet
{
    public const string SectionName = "Shares";

    private readonly Dictionary<string, ShareCredentials> _byDevice;

    public ShareCredentialSet(IEnumerable<KeyValuePair<string, ShareCredentials>> credentials) =>
        _byDevice = new Dictionary<string, ShareCredentials>(credentials, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets a set with no sign-ins: every folder is opened as the service is.</summary>
    public static ShareCredentialSet Empty { get; } = new([]);

    /// <summary>The sign-ins in a configuration's JSON. A missing section, or an entry without a user name, is no sign-in.</summary>
    public static ShareCredentialSet FromJson(ReadOnlySpan<byte> json)
    {
        using var document = JsonDocument.Parse(json.ToArray());
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty(SectionName, out var shares)
            || shares.ValueKind != JsonValueKind.Object)
        {
            return Empty;
        }

        var found = new List<KeyValuePair<string, ShareCredentials>>();
        foreach (var device in shares.EnumerateObject())
        {
            var userName = device.Value.ValueKind == JsonValueKind.Object && device.Value.TryGetProperty("UserName", out var user) ? user.GetString() : null;
            if (string.IsNullOrWhiteSpace(userName))
            {
                continue;
            }

            var password = device.Value.TryGetProperty("Password", out var secret) ? secret.GetString() : null;
            found.Add(new(device.Name, new ShareCredentials(userName.Trim(), password ?? string.Empty)));
        }

        return new ShareCredentialSet(found);
    }

    /// <summary>The sign-in of the folder with this device id, or null when it has none.</summary>
    public ShareCredentials? Find(string externalDeviceId) => _byDevice.GetValueOrDefault(externalDeviceId);
}
