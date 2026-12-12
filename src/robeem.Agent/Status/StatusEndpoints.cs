using System.Globalization;
using System.Net;
using System.Text;
using robeem.Agent.Storage;
using robeem.Agent.Sync;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Status;

/// <summary>
/// The page an administrator opens on the office computer (<c>http://127.0.0.1:5199/</c>): is the server reachable, which machines are
/// connected, when punches were last taken from each and how many. Read only; served on the loopback address, so only that computer sees it.
/// </summary>
public static class StatusEndpoints
{
    public static void MapStatus(this WebApplication app)
    {
        app.MapGet("/status.json", (AgentRuntime runtime, AgentStateStore state, Outbox outbox, Microsoft.Extensions.Options.IOptions<AgentOptions> options) =>
            Results.Json(Build(runtime, state, outbox, options.Value)));

        app.MapGet("/", (AgentRuntime runtime, AgentStateStore state, Outbox outbox, Microsoft.Extensions.Options.IOptions<AgentOptions> options) =>
            Results.Content(Render(Build(runtime, state, outbox, options.Value)), "text/html; charset=utf-8"));

        app.MapWaiting();
    }

    public static AgentStatus Build(AgentRuntime runtime, AgentStateStore state, Outbox outbox, AgentOptions options) => new()
    {
        Agent = options.Name.Length > 0 ? options.Name : options.AgentKey,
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
            .Append(E(status.Agent)).Append(" &middot; tenant ").Append(E(status.Tenant)).Append(" &middot; version ").Append(E(status.Version))
            .Append(" &middot; started ").Append(At(status.StartedAt)).Append("</p>");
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
        page.Append("<p>Next extraction: <b>").Append(Next(status.NextExtractionAt)).Append("</b>.");
        if (status.LastSyncNow is { } sync)
        {
            page.Append(" Last <i>Sync now</i> from the server (request ").Append(sync.RequestId.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(At(sync.CompletedAt)).Append("): ").Append(E(sync.Summary));
        }

        page.Append("</p>");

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
            .Append(".ok{color:#0a7d33;font-weight:600}.bad{color:#b3261e;font-weight:600}.muted{color:#666}.pager{margin:1rem 0}.pager *{margin-right:.6rem}</style></head><body>");
    }
}
