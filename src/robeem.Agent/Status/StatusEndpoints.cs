using System.Globalization;
using System.Net;
using System.Text;
using robeem.Agent.Logging;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Status;

/// <summary>
/// The page an administrator opens on the office computer (<c>http://127.0.0.1:5199/</c>): is the server reachable, which machines are
/// connected, when punches were last taken from each and how many. It only shows, with one exception: <i>Sync now</i> reads the machines and
/// folders at once (it changes nothing on a machine, like every read the agent makes). Served on the loopback address, so only that computer sees it.
/// </summary>
public static class StatusEndpoints
{
    /// <summary>How long <i>Connect now</i> waits for the server before it says that it did not answer.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);

    public static void MapStatus(this WebApplication app)
    {
        app.MapGet("/status.json", (AgentRuntime runtime, AgentStateStore state, Outbox outbox, SyncNowCoordinator sync, Microsoft.Extensions.Options.IOptions<AgentOptions> options) =>
            Results.Json(Build(runtime, state, outbox, options.Value, sync)));

        app.MapGet("/", (AgentRuntime runtime, AgentStateStore state, Outbox outbox, SyncNowCoordinator sync, Microsoft.Extensions.Options.IOptions<AgentOptions> options) =>
            Results.Content(Render(Build(runtime, state, outbox, options.Value, sync)), "text/html; charset=utf-8"));

        // Only this page may press it: another web page the person has open must not be able to make the agent read its machines.
        app.MapPost("/sync-now", (HttpContext context, SyncNowCoordinator sync, IHostApplicationLifetime lifetime) =>
        {
            if (!IsFromThisComputersPage(context.Request))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            sync.TryStartLocal(lifetime.ApplicationStopping);
            return Results.Redirect("/");
        });

        // Makes the very call the heartbeat makes, now, and answers with what it came to: the page shows the result as soon as it is back.
        app.MapPost("/connect-now", async (HttpContext context, HeartbeatWorker heartbeat, AgentRuntime runtime, IHostApplicationLifetime lifetime) =>
        {
            if (!IsFromThisComputersPage(context.Request))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            // A server that does not answer must not hold the page for the HTTP client's two minutes.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
            limit.CancelAfter(ConnectTimeout);
            runtime.ConnectAttempted(await heartbeat.RunOnceAsync(limit.Token));
            return Results.Redirect("/");
        });

        app.MapWaiting();
        app.MapLogs();
    }

    /// <summary>
    /// Whether a request is the status page's own: addressed to the loopback name (not a name that a hostile site has pointed at this computer),
    /// and, when the browser says where it came from, from this very page.
    /// </summary>
    public static bool IsFromThisComputersPage(HttpRequest request)
    {
        if (request.Host.Host is not ("127.0.0.1" or "localhost" or "[::1]"))
        {
            return false;
        }

        return !request.Headers.TryGetValue("Origin", out var origin)
            || (origin.Count == 1 && string.Equals(origin[0], $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase));
    }

    public static AgentStatus Build(AgentRuntime runtime, AgentStateStore state, Outbox outbox, AgentOptions options, SyncNowCoordinator? sync = null) => new()
    {
        SyncRunning = sync?.IsRunning ?? false,
        LastLocalSync = sync?.LastLocal,
        LastConnection = runtime.LastConnectAttempt,
        LogFolder = LogFiles.Folder(options.ResolveDataFolder()),
        Agent = options.Name.Length > 0 ? options.Name : options.AgentKey,
        AgentKey = options.AgentKey,
        Instance = options.Instance,
        StatusPort = options.StatusPort,
        Tenant = options.TenantId,
        Server = options.BaseUrl,
        Version = typeof(StatusEndpoints).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
        StartedAt = runtime.StartedAt,
        ServerReachable = runtime.ServerReachable,
        LastContactAt = runtime.LastContactAt,
        Problem = runtime.Problem,
        PunchesWaiting = state.Snapshot().Sum(d => outbox.PunchesWaiting(d.DeviceId)),
        NextExtractionAt = runtime.NextExtractionAt,
        LastSyncNow = runtime.LastSyncReport,
        Devices = runtime.Config.Devices
            .Select(a => (Assignment: a, State: state.Get(a.DeviceId)))
            .Select(x => new DeviceStatusRow
            {
                DeviceId = x.Assignment.DeviceId,
                Name = x.Assignment.Name,
                Address = x.Assignment.Port is { } port ? $"{x.Assignment.Host}:{port}" : x.Assignment.Host,
                Connection = x.State.ConnectionState,
                Problem = x.State.ErrorMessage,
                Firmware = x.State.Firmware,
                LastContactAt = x.State.LastContactAt,
                LastExtractionAt = x.State.LastExtractionAt,
                NextExtractionAt = runtime.NextRoundOf(x.Assignment.DriverKey == AgentProtocol.FolderDriver ? FolderPoller.Source : DevicePoller.Source),
                LastExtractionCount = x.State.LastExtractionCount,
                TotalExtracted = x.State.TotalExtracted,
                TotalDelivered = x.State.TotalDelivered,
                Waiting = outbox.PunchesWaiting(x.Assignment.DeviceId),
                IsFolder = x.Assignment.DriverKey == AgentProtocol.FolderDriver,
                WaitingFiles = x.Assignment.DriverKey == AgentProtocol.FolderDriver ? FolderFiles.CountWaiting(x.Assignment.Host) : 0,
            })
            .ToList(),
    };

    public static string Render(AgentStatus status)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
        static string At(DateTimeOffset? at) => at is { } value ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "never";

        static string Next(DateTimeOffset? at) => at is { } value ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "—";

        var page = StartPage("robeem agent", refresh: true);
        page.Append("<h1>robeem attendance agent</h1><p class=\"muted\">")
            .Append(E(status.Agent)).Append(" &middot; ").Append(status.Instance.Length > 0 ? "additional agent " : "agent ").Append(E(status.AgentKey))
            .Append(" &middot; status page port ").Append(status.StatusPort.ToString(CultureInfo.InvariantCulture))
            .Append(" &middot; tenant ").Append(E(status.Tenant)).Append(" &middot; version ").Append(E(status.Version))
            .Append(" &middot; started ").Append(At(status.StartedAt)).Append("</p>");
        page.Append("<p><a href=\"/logs\">View the log files</a> <span class=\"muted\">(").Append(E(status.LogFolder)).Append(")</span></p>");
        page.Append("<p>Server ").Append(E(status.Server)).Append(": ")
            .Append(status.ServerReachable ? "<span class=\"ok\">reachable</span>" : "<span class=\"bad\">not reachable</span>")
            .Append(" (last contact ").Append(At(status.LastContactAt)).Append(").");
        if (status.Problem.Length > 0)
        {
            page.Append(" <span class=\"bad\">").Append(E(status.Problem)).Append("</span>");
        }

        page.Append(" Punches waiting to be sent: <b>").Append(status.PunchesWaiting.ToString(CultureInfo.InvariantCulture)).Append("</b>");
        if (status.PunchesWaiting > 0)
        {
            page.Append(" (<a href=\"/waiting\">show them</a>)");
        }

        page.Append(".</p>");

        // The answer to Connect now, as the call itself came out: how long, and what the server said, or why it could not be reached.
        page.Append("<div class=\"sync\"><form method=\"post\" action=\"/connect-now\" style=\"display:inline\"><button type=\"submit\" title=\"Call the server now, as the agent does every few seconds, and show what it answers.\">Connect now</button></form> ");
        if (status.LastConnection is { } attempt)
        {
            var took = attempt.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);
            page.Append("Connection test (").Append(At(attempt.At)).Append("): ");
            if (attempt.Succeeded)
            {
                page.Append("<span class=\"ok\">Connected</span> to ").Append(E(status.Server)).Append(" in ").Append(took)
                    .Append(" ms. The server accepted this agent and its heartbeat, and named ")
                    .Append(attempt.Devices.ToString(CultureInfo.InvariantCulture)).Append(attempt.Devices == 1 ? " machine or folder." : " machines and folders.");
            }
            else
            {
                page.Append("<span class=\"bad\">Could not connect</span> to ").Append(E(status.Server)).Append(" (").Append(took).Append(" ms): ").Append(E(attempt.Problem));
            }
        }

        page.Append("</div>");
        page.Append("<div class=\"sync\">Next extraction: <b>").Append(Next(status.NextExtractionAt)).Append("</b>. ");
        if (status.SyncRunning)
        {
            page.Append("<b>Sync now is running&hellip;</b> ");
        }
        else
        {
            page.Append("<form method=\"post\" action=\"/sync-now\" style=\"display:inline\"><button type=\"submit\" title=\"Read the machines and folders now and send what is found to the server, instead of waiting for the next extraction.\">Sync now</button></form> ");
        }

        if (status.LastLocalSync is { } local)
        {
            page.Append("Last <i>Sync now</i> on this computer (").Append(At(local.CompletedAt)).Append("): ").Append(E(local.Summary));
        }

        if (status.LastSyncNow is { } sync)
        {
            page.Append(" Last <i>Sync now</i> from the server (request ").Append(sync.RequestId.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(At(sync.CompletedAt)).Append("): ").Append(E(sync.Summary));
        }

        page.Append("</div>");

        page.Append("<table><thead><tr><th>Machine</th><th>Address</th><th>Connection</th><th>Last extraction</th><th>Next extraction</th><th>Taken (last / total)</th><th>Delivered</th><th>Waiting</th><th>Firmware</th></tr></thead><tbody>");
        foreach (var d in status.Devices)
        {
            var good = d.Connection == "Connected";
            page.Append("<tr><td>").Append(E(d.Name)).Append(d.IsFolder ? " <span class=\"muted\">(folder)</span>" : string.Empty).Append("</td><td>").Append(E(d.Address)).Append("</td><td>")
                .Append(good ? "<span class=\"ok\">Connected</span>" : $"<span class=\"{(d.Connection == "Unreachable" ? "bad" : "muted")}\">{E(d.Connection)}</span>");
            if (d.Problem.Length > 0)
            {
                page.Append("<br><span class=\"muted\">").Append(E(d.Problem)).Append("</span>");
            }

            page.Append("</td><td>").Append(At(d.LastExtractionAt)).Append("</td><td>").Append(Next(d.NextExtractionAt)).Append("</td><td>")
                .Append(d.LastExtractionCount.ToString(CultureInfo.InvariantCulture)).Append(" / ").Append(d.TotalExtracted.ToString(CultureInfo.InvariantCulture))
                .Append("</td><td>").Append(d.TotalDelivered.ToString(CultureInfo.InvariantCulture))
                .Append("</td><td>");
            if (d.IsFolder)
            {
                page.Append(d.WaitingFiles.ToString(CultureInfo.InvariantCulture)).Append(d.WaitingFiles == 1 ? " file" : " files");
            }
            else if (d.Waiting > 0)
            {
                page.Append("<a href=\"/waiting?device=").Append(d.DeviceId.ToString(CultureInfo.InvariantCulture)).Append("\">")
                    .Append(d.Waiting.ToString(CultureInfo.InvariantCulture)).Append("</a>");
            }
            else
            {
                page.Append('0');
            }

            page.Append("</td><td>").Append(E(d.Firmware)).Append("</td></tr>");
        }

        if (status.Devices.Count == 0)
        {
            page.Append("<tr><td colspan=\"9\" class=\"muted\">No machine is assigned to this agent yet. Add one on the Devices screen of robeem.</td></tr>");
        }

        return page.Append("</tbody></table></body></html>").ToString();
    }

    /// <summary>The start of every page of the agent: the document head with its one style sheet, and the opening of the body.</summary>
    internal static StringBuilder StartPage(string title, bool refresh)
    {
        var page = new StringBuilder("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        if (refresh)
        {
            page.Append("<meta http-equiv=\"refresh\" content=\"10\">");
        }

        return page.Append("<title>").Append(WebUtility.HtmlEncode(title)).Append("</title><style>body{font-family:Segoe UI,sans-serif;margin:2rem;color:#222}")
            .Append("table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #ddd;padding:.45rem .6rem;text-align:left}")
            .Append(".ok{color:#0a7d33;font-weight:600}.bad{color:#b3261e;font-weight:600}.muted{color:#666}.sync{margin:1rem 0}.pager{margin:1rem 0}.pager *{margin-right:.6rem}</style></head><body>");
    }
}
