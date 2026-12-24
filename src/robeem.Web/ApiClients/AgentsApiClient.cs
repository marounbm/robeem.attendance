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

    public async Task<AgentDeleteResult> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        using var response = await _http.DeleteAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new AgentDeleteResult(false, null);
        }

        // The server says why an agent cannot be deleted: it is online, or a connection still names it.
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return new AgentDeleteResult(true, await ReadProblemAsync(response, cancellationToken));
        }

        await ApiResponses.EnsureSuccessAsync(response, cancellationToken);
        return new AgentDeleteResult(true, null);
    }

    public Task<AgentPackageResult?> DownloadPackageAsync(int id, string platform, CancellationToken cancellationToken) =>
        DownloadAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}/package?platform={Uri.EscapeDataString(platform)}", "robeem-agent.zip", cancellationToken);

    public Task<AgentPackageResult?> DownloadConfigurationAsync(int id, CancellationToken cancellationToken) =>
        DownloadAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}/configuration", "agent.bin", cancellationToken);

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

    private async Task<AgentPackageResult?> DownloadAsync(string url, string defaultName, CancellationToken cancellationToken)
    {
        // Only the headers are waited for: the package (40 to 50 MB) is read as it is sent on to the browser, not held whole first.
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var handedOver = false;
        try
        {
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
            var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName ?? defaultName;
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            handedOver = true;
            return new AgentPackageResult(stream, name.Trim('"'), response.Content.Headers.ContentLength, response);
        }
        finally
        {
            if (!handedOver)
            {
                response.Dispose();
            }
        }
    }
}
