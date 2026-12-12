using System.Globalization;
using System.IO.Compression;

namespace robeem.Agent.Storage;

/// <summary>
/// The files of a watched folder: which ones are exports waiting to be sent, and what is done with a file afterwards. A file that was sent
/// is zipped into the <c>processed</c> subfolder and removed; one the server will not take is moved to <c>rejected</c>, with the reason
/// beside it. The agent never changes a file in any other way, and never looks inside a subfolder.
/// </summary>
public static class FolderFiles
{
    public const string ProcessedFolder = "processed";

    public const string RejectedFolder = "rejected";

    private static readonly string[] TemporaryExtensions = [".tmp", ".part", ".partial", ".crdownload", ".download", ".lock"];

    /// <summary>
    /// The files of <paramref name="folder"/> that are exports waiting to go, oldest first: not hidden, not an editor's or a download's
    /// temporary file, and left alone for at least <paramref name="settle"/> so that one still being written is not taken half done.
    /// </summary>
    public static IReadOnlyList<FileInfo> Waiting(string folder, TimeSpan settle, DateTime now) =>
        new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0
                && !f.Name.StartsWith("~$", StringComparison.Ordinal)
                && !f.Name.StartsWith('.')
                && !TemporaryExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)
                && now - f.LastWriteTime >= settle)
            .OrderBy(f => f.LastWriteTime)
            .ThenBy(f => f.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>How many files wait in <paramref name="folder"/>; 0 when there is no such folder.</summary>
    public static int CountWaiting(string folder) =>
        Directory.Exists(folder) ? Waiting(folder, TimeSpan.Zero, DateTime.Now).Count : 0;

    /// <summary>Zips <paramref name="file"/> into the folder's <c>processed</c> subfolder and removes it. A crash half-way leaves the file where it was.</summary>
    public static string Archive(FileInfo file, DateTime now)
    {
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryName!, ProcessedFolder)).FullName;
        var target = Unique(folder, $"{Path.GetFileNameWithoutExtension(file.Name)}_{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}", ".zip");

        // Written under another name and moved into place, so that a zip cut short is never taken for the record of a file.
        var temporary = target + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(file.FullName, file.Name, CompressionLevel.Optimal);
            }

            File.Move(temporary, target);
        }
        finally
        {
            File.Delete(temporary);
        }

        file.Delete();
        return target;
    }

    /// <summary>Moves a file the server will not take to the <c>rejected</c> subfolder, with the reason in a text file beside it.</summary>
    public static string SetAside(FileInfo file, string reason, DateTime now)
    {
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryName!, RejectedFolder)).FullName;
        var target = Unique(folder, $"{Path.GetFileNameWithoutExtension(file.Name)}_{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}", file.Extension);
        file.MoveTo(target);
        File.WriteAllText(target + ".reason.txt", reason);
        return target;
    }

    private static string Unique(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name}-{i}{extension}");
        }

        return path;
    }
}
