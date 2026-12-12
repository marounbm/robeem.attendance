using System.Globalization;
using System.Net;
using System.Text;
using robeem.Agent.Storage;
using robeem.Agent.Sync;

namespace robeem.Agent.Status;

/// <summary>
/// <c>http://127.0.0.1:5199/waiting</c>: the punches that have been read from the machines and are waiting to go to the server, in the
/// order they will go, a page at a time. Read only: it shows the queue and never changes it.
/// </summary>
public static class WaitingEndpoints
{
    public const int DefaultPageSize = 20;

    public static readonly IReadOnlyList<int> PageSizes = [10, 20, 50, 100, 200];

    public static void MapWaiting(this WebApplication app)
    {
        app.MapGet("/waiting", (AgentRuntime runtime, Outbox outbox, int? device, int? page, int? pageSize) =>
        {
            var size = pageSize is { } asked && PageSizes.Contains(asked) ? asked : DefaultPageSize;
            var names = runtime.Config.Devices.ToDictionary(d => d.DeviceId, d => d.Name);
            var waiting = outbox.Waiting(device, Math.Max(page ?? 1, 1), size);
            return Results.Content(Render(waiting, device, names), "text/html; charset=utf-8");
        });
    }

    public static string Render(Outbox.WaitingPage waiting, int? device, IReadOnlyDictionary<int, string> machineNames)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
        static string N(int number) => number.ToString(CultureInfo.InvariantCulture);
        string Machine(int id) => machineNames.TryGetValue(id, out var name) ? name : $"Machine {id}";

        // Every link keeps the machine and the page size, so that paging never drops a choice.
        string Link(int? onDevice, int toPage, int size) =>
            "/waiting?" + (onDevice is { } id ? $"device={N(id)}&amp;" : string.Empty) + $"page={N(toPage)}&amp;pageSize={N(size)}";

        var page = StatusEndpoints.StartPage("Punches waiting - Robeem agent", refresh: false);
        page.Append("<p><a href=\"/\">&larr; Back to the status page</a></p><h1>Punches waiting to be sent</h1>")
            .Append("<p class=\"muted\">These punches were read from the machines and are saved on this computer. They go to the server in this order ")
            .Append("as soon as it can be reached, and leave this list when it has confirmed them. They are also still on the machine: the agent never clears it.</p>");

        page.Append("<p>Machine: ").Append(device is null ? "<b>All</b>" : $"<a href=\"{Link(null, 1, waiting.PageSize)}\">All</a>");
        foreach (var (id, name) in machineNames.OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase))
        {
            page.Append(" &middot; ").Append(device == id ? $"<b>{E(name)}</b>" : $"<a href=\"{Link(id, 1, waiting.PageSize)}\">{E(name)}</a>");
        }

        page.Append("</p><p><b>").Append(N(waiting.Total)).Append("</b> waiting. Per page:");
        foreach (var size in PageSizes)
        {
            page.Append(' ').Append(size == waiting.PageSize ? $"<b>{N(size)}</b>" : $"<a href=\"{Link(device, 1, size)}\">{N(size)}</a>");
        }

        page.Append("</p>");

        page.Append("<table><thead><tr><th>#</th><th>Machine</th><th>User id on the machine</th><th>Time on the machine</th><th>Type</th><th>Taken from the machine</th></tr></thead><tbody>");
        var number = (waiting.Page - 1) * waiting.PageSize;
        foreach (var item in waiting.Items)
        {
            number++;
            page.Append("<tr><td>").Append(N(number)).Append("</td><td>").Append(E(Machine(item.DeviceId)))
                .Append("</td><td>").Append(E(item.Punch.EmployeeId))
                .Append("</td><td>").Append(E(item.Punch.Timestamp.Replace('T', ' ')))
                .Append("</td><td>").Append(item.Punch.Type is { Length: > 0 } type ? E(type) : "<span class=\"muted\">not labelled</span>")
                .Append("</td><td>").Append(item.ExtractedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                .Append("</td></tr>");
        }

        if (waiting.Items.Count == 0)
        {
            page.Append("<tr><td colspan=\"6\" class=\"muted\">Nothing is waiting: every punch that was read has been delivered.</td></tr>");
        }

        page.Append("</tbody></table><p class=\"pager\">");
        if (waiting.Page > 1)
        {
            page.Append($"<a href=\"{Link(device, 1, waiting.PageSize)}\">&laquo; First</a><a href=\"{Link(device, waiting.Page - 1, waiting.PageSize)}\">&lsaquo; Previous</a>");
        }

        page.Append("<span>Page ").Append(N(waiting.Page)).Append(" of ").Append(N(waiting.PageCount)).Append("</span>");
        if (waiting.Page < waiting.PageCount)
        {
            page.Append($"<a href=\"{Link(device, waiting.Page + 1, waiting.PageSize)}\">Next &rsaquo;</a><a href=\"{Link(device, waiting.PageCount, waiting.PageSize)}\">Last &raquo;</a>");
        }

        return page.Append("</p></body></html>").ToString();
    }
}
