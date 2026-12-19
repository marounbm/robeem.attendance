using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using robeem.Contracts.Attendance;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Cloud;

/// <summary>The agent's calls to the tenant's Api. Every call carries the agent's token; none logs it.</summary>
public sealed class CloudClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _prefix;

    public CloudClient(HttpClient http, IOptions<AgentOptions> options)
    {
        _http = http;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.Token);
        _prefix = $"{AgentProtocol.RoutePrefix}/{Uri.EscapeDataString(options.Value.TenantId)}/";
    }

    /// <summary>Gets what went wrong with the last call that failed, in words for this computer's status page.</summary>
    public string LastProblem { get; private set; } = string.Empty;

    /// <summary>Gets why the last call that could not reach the server did not (no such host, refused, certificate, timed out); empty otherwise. Never holds the token.</summary>
    public string LastDetail { get; private set; } = string.Empty;

    /// <summary>The agent's configuration, or null when the server did not give it (the reason is in <see cref="LastProblem"/>).</summary>
    public async Task<AgentConfigResponse?> GetConfigAsync(CancellationToken cancellationToken) =>
        await TryAsync(
            async () =>
            {
                using var response = await _http.GetAsync(_prefix + AgentProtocol.ConfigPath, cancellationToken);
                return Succeeded(response) ? await response.Content.ReadFromJsonAsync<AgentConfigResponse>(Json, cancellationToken) : null;
            });

    public async Task<bool> SendHeartbeatAsync(AgentHeartbeatRequest request, CancellationToken cancellationToken) =>
        await TryAsync(
            async () =>
            {
                using var response = await _http.PostAsJsonAsync(_prefix + AgentProtocol.HeartbeatPath, request, Json, cancellationToken);
                return Succeeded(response) ? true : (bool?)null;
            }) is true;

    public async Task<PunchDelivery> SendPunchesAsync(AgentPunchBatch batch, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(_prefix + AgentProtocol.PunchesPath, batch, Json, cancellationToken);
            if (Succeeded(response))
            {
                return PunchDelivery.Delivered;
            }

            // The server looked at the batch and will not take it as it is: a device it does not know, or punches it could not store.
            // Anything else (no tenant, a bad token, too many requests, a server fault) may pass: the batch waits.
            return response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.RequestEntityTooLarge
                ? PunchDelivery.Refused
                : PunchDelivery.Retry;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LastProblem = "The server could not be reached.";
            return PunchDelivery.Retry;
        }
    }

    /// <summary>
    /// Sends an exported file found in a watched folder, whole. The server reads it by its connector's payload format. Only what the server
    /// confirmed is <see cref="PunchDelivery.Delivered"/>; the file stays where it is until then.
    /// </summary>
    public async Task<FileDelivery> SendFileAsync(int deviceId, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            using var body = new ByteArrayContent(content);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var response = await _http.PostAsync($"{_prefix}{AgentProtocol.FilesPath}/{deviceId}?name={Uri.EscapeDataString(fileName)}", body, cancellationToken);
            if (Succeeded(response))
            {
                var result = await response.Content.ReadFromJsonAsync<AttendanceIngestionResult>(Json, cancellationToken);
                return new FileDelivery(PunchDelivery.Delivered, result?.RecordsIngested ?? 0);
            }

            // The server looked at the file and will not take it as it is: a folder it does not know, or a file it cannot read.
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.RequestEntityTooLarge)
            {
                return new FileDelivery(PunchDelivery.Refused, Message: await ReasonAsync(response, cancellationToken));
            }

            return new FileDelivery(PunchDelivery.Retry);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LastProblem = "The server could not be reached.";
            return new FileDelivery(PunchDelivery.Retry);
        }
    }

    private static async Task<string> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var root = document.RootElement;
            var reason = root.TryGetProperty("detail", out var detail) && detail.GetString() is { Length: > 0 } text
                ? text
                : root.TryGetProperty("title", out var title)
                    ? title.GetString() ?? string.Empty
                    : string.Empty;
            return reason.Length <= 300 ? reason : reason[..300];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return $"The server answered {(int)response.StatusCode}.";
        }
    }

    private static string Describe(Exception ex)
    {
        var text = ex switch
        {
            TaskCanceledException => "The server did not answer in time.",
            HttpRequestException http => http.InnerException?.Message ?? http.Message,
            JsonException => "The server's answer could not be read.",
            _ => ex.Message,
        };
        return text.Length <= 200 ? text : text[..200];
    }

    private bool Succeeded(HttpResponseMessage response)
    {
        LastDetail = string.Empty;
        if (response.IsSuccessStatusCode)
        {
            LastProblem = string.Empty;
            return true;
        }

        LastProblem = response.StatusCode == HttpStatusCode.Unauthorized
            ? "The server did not accept this agent's token. Every download of a package replaces the token, so the agent must be installed from the latest package: unzip all of it, then run its installer from that folder (an installer run on its own keeps the old token). Or download a new package from the Agents screen."
            : $"The server answered {(int)response.StatusCode}.";
        return false;
    }

    private async Task<T?> TryAsync<T>(Func<Task<T?>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            LastProblem = "The server could not be reached.";
            LastDetail = Describe(ex);
            return default;
        }
    }
}
