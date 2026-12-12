using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Web.ApiClients;

public sealed class AgentsApiClient : IAgentsApiClient
{
    private const string Path = "api/attendance/agents";

    private readonly HttpClient _http;

    public AgentsApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<IReadOnlyList<AgentItem>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(Path, cancellationToken);
        return await ApiResponses.ReadAsync<List<AgentItem>>(response, cancellationToken);
    }

    public async Task<ApiSaveResult> CreateAsync(AgentInput input, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(Path, input, cancellationToken);
        return await ApiResponses.SaveAsync<AgentInput>(response, null, cancellationToken);
    }

    public async Task<ApiSaveResult> UpdateAsync(int id, AgentInput input, CancellationToken cancellationToken)
    {
        using var response = await _http.PutAsJsonAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}", input, cancellationToken);
        return await ApiResponses.SaveAsync<AgentInput>(response, id, cancellationToken);
    }

    public async Task<IReadOnlyList<AgentPlatformItem>> ListPlatformsAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync($"{Path}/platforms", cancellationToken);
        return await ApiResponses.ReadAsync<List<AgentPlatformItem>>(response, cancellationToken);
    }

    public async Task<AgentSyncNowResult> SyncNowAsync(int id, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}/sync-now", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new AgentSyncNowResult(false, null);
        }

        // The server says why an agent cannot sync now: switched off, not online, or a sync already waiting.
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return new AgentSyncNowResult(true, await ReadProblemAsync(response, cancellationToken));
        }

        await ApiResponses.EnsureSuccessAsync(response, cancellationToken);
        return new AgentSyncNowResult(true, null);
    }

    public async Task<AgentPackageResult?> DownloadPackageAsync(int id, string platform, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}/package?platform={Uri.EscapeDataString(platform)}", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        // The server will not make a package it cannot make properly (no published agent, or an address that is not https): it says why.
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest)
        {
            return new AgentPackageResult(null, string.Empty, await ReadProblemAsync(response, cancellationToken));
        }

        await ApiResponses.EnsureSuccessAsync(response, cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName ?? "robeem-agent.zip";
        return new AgentPackageResult(await response.Content.ReadAsByteArrayAsync(cancellationToken), name.Trim('"'), null);
    }

    private static async Task<string> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            var title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
            var detail = root.TryGetProperty("detail", out var d) ? d.GetString() : null;
            return string.Join(" ", new[] { title, detail }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }
        catch (JsonException)
        {
            return "The server could not make the package.";
        }
    }
}
