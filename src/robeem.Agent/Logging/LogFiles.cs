using System.Globalization;

namespace robeem.Agent.Logging;

/// <summary>
/// The agent's log files: <c>%ProgramData%\Robeem Agent\logs\agent-yyyyMMdd.log</c>, one file a day, of which the last
/// <see cref="KeepDays"/> days are kept. Purging goes by the date in the name, so a day on which nothing was logged does not make an old file live longer.
/// </summary>
public static class LogFiles
{
    public const string FolderName = "logs";

    public const string Prefix = "agent-";

    public const int KeepDays = 10;

    /// <summary>The folder the log files are in, under the agent's data folder.</summary>
    public static string Folder(string dataFolder) => Path.Combine(dataFolder, FolderName);

    /// <summary>The pattern the file sink writes to: it puts the day before the extension.</summary>
    public static string FilePattern(string dataFolder) => Path.Combine(Folder(dataFolder), Prefix + ".log");

    /// <summary>Deletes the log files of days before the last <paramref name="keepDays"/> (today counts as one). Returns how many were deleted; files that are not ours are left alone.</summary>
    public static int Purge(string dataFolder, DateOnly today, int keepDays = KeepDays)
    {
        var folder = Folder(dataFolder);
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var oldest = today.AddDays(1 - Math.Max(1, keepDays));
        var deleted = 0;
        foreach (var path in Directory.EnumerateFiles(folder, Prefix + "*.log"))
        {
            if (DayOf(Path.GetFileName(path)) is { } day && day < oldest)
            {
                try
                {
                    File.Delete(path);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use or not ours to delete: it is looked at again at the next purge.
                }
            }
        }

        return deleted;
    }

    /// <summary>
    /// Writes a problem found before logging is set up (a configuration that cannot be used), where the log will be read, since a service
    /// has no console. Never throws: the problem is also on the standard error.
    /// </summary>
    public static void WriteStartupProblem(string dataFolder, DateTimeOffset now, IEnumerable<string> problems)
    {
        try
        {
            Directory.CreateDirectory(Folder(dataFolder));
            var path = Path.Combine(Folder(dataFolder), $"{Prefix}{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
            var lines = problems.Select(p => $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)} [ERR] The agent did not start: {p}");
            File.AppendAllLines(path, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"The log could not be written: {ex.Message}");
        }
    }

    /// <summary>The day in a log file's name (<c>agent-20261212.log</c>, or <c>agent-20261212_001.log</c> when a day's file was split), or null.</summary>
    public static DateOnly? DayOf(string fileName) =>
        fileName.StartsWith(Prefix, StringComparison.Ordinal)
        && fileName.Length >= Prefix.Length + 8
        && DateOnly.TryParseExact(fileName.AsSpan(Prefix.Length, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
}
