using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using robeem.Agent.Logging;

namespace robeem.Agent.Status;

/// <summary>
/// <c>http://127.0.0.1:5199/logs</c>: the agent's log files (<c>agent-yyyyMMdd.log</c>), newest first, and each file as plain text. Read only,
/// and only the agent's own log files: a name that is not exactly one of them is not found, whatever path it tries to spell.
/// </summary>
public static partial class LogEndpoints
{
    /// <summary>The most of a file that is shown (its end); a day's log can be large, and the end is what a person looks for.</summary>
    public const int MaxBytes = 1024 * 1024;

    public static void MapLogs(this WebApplication app)
    {
        app.MapGet("/logs", (LogSettings settings) =>
            Results.Content(RenderList(List(LogFiles.Folder(settings.DataFolder)), LogFiles.Folder(settings.DataFolder)), "text/html; charset=utf-8"));

        app.MapGet("/logs/{name}", (string name, LogSettings settings) =>
        {
            var path = Resolve(LogFiles.Folder(settings.DataFolder), name);
            return path is null ? Results.NotFound() : Results.Text(Read(path), "text/plain; charset=utf-8");
        });
    }

    /// <summary>Whether <paramref name="name"/> is exactly the name of one of the agent's log files: no folder, no other file.</summary>
    public static bool IsLogFileName(string? name) => name is not null && LogName().IsMatch(name);

    /// <summary>The log files in <paramref name="folder"/>, newest first; empty when there is no folder.</summary>
    public static IReadOnlyList<LogFileItem> List(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return new DirectoryInfo(folder).EnumerateFiles(LogFiles.Prefix + "*.log")
            .Where(f => IsLogFileName(f.Name))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new LogFileItem(f.Name, f.Length, f.LastWriteTime))
            .ToList();
    }

    /// <summary>The full path of the log file called <paramref name="name"/>, or null when there is no such agent log file.</summary>
    public static string? Resolve(string folder, string name)
    {
        if (!IsLogFileName(name))
        {
            return null;
        }

        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The file's text, or its last <see cref="MaxBytes"/> (from a whole line) with a note saying so. Opened to share: the agent is writing it.</summary>
    public static string Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        var cut = length > MaxBytes;
        if (cut)
        {
            stream.Seek(length - MaxBytes, SeekOrigin.Begin);
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        if (!cut)
        {
            return text;
        }

        // Start from a whole line: the cut fell somewhere inside one.
        var firstLine = text.IndexOf('\n', StringComparison.Ordinal);
        var shown = firstLine >= 0 ? text[(firstLine + 1)..] : text;
        return $"[Only the last {MaxBytes / 1024} KB of this {length / 1024} KB file is shown. Open the file itself, in the logs folder, for the rest.]{Environment.NewLine}{shown}";
    }

    public static string RenderList(IReadOnlyList<LogFileItem> files, string folder)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

        var page = StatusEndpoints.StartPage("Log files - robeem agent", refresh: false);
        page.Append("<p><a href=\"/\">&larr; Back to the status page</a></p><h1>Log files</h1>")
            .Append("<p class=\"muted\">What the agent did and what went wrong: punches taken from a machine, files sent, every Sync now, a machine or folder it could not read. ")
            .Append("One file a day; the last ").Append(LogFiles.KeepDays.ToString(CultureInfo.InvariantCulture)).Append(" days are kept. They are in <code>").Append(E(folder)).Append("</code>.</p>");

        page.Append("<table><thead><tr><th>File</th><th>Size</th><th>Last written</th></tr></thead><tbody>");
        foreach (var file in files)
        {
            page.Append("<tr><td><a href=\"/logs/").Append(Uri.EscapeDataString(file.Name)).Append("\">").Append(E(file.Name)).Append("</a></td><td>")
                .Append(Size(file.Bytes)).Append("</td><td>")
                .Append(file.LastWrittenAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append("</td></tr>");
        }

        if (files.Count == 0)
        {
            page.Append("<tr><td colspan=\"3\" class=\"muted\">There is no log file yet.</td></tr>");
        }

        return page.Append("</tbody></table></body></html>").ToString();
    }

    private static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes.ToString(CultureInfo.InvariantCulture)} B" : $"{(bytes / 1024).ToString(CultureInfo.InvariantCulture)} KB";

    [GeneratedRegex(@"^agent-\d{8}(_\d{3})?\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex LogName();

    /// <summary>One log file as the list shows it.</summary>
    public sealed record LogFileItem(string Name, long Bytes, DateTime LastWrittenAt);
}
