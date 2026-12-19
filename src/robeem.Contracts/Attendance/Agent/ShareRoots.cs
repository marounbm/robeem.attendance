namespace robeem.Contracts.Attendance.Agent;

/// <summary>Reads the share out of a network path. Shared by the server (which decides whose sign-in a package carries) and the agent (which signs in).</summary>
public static class ShareRoots
{
    /// <summary>The share a path is on (<c>\\server\share</c>), or null when it is not a network path.</summary>
    public static string? Of(string? path)
    {
        if (path is null || !path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return null;
        }

        var parts = path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $@"\\{parts[0]}\{parts[1]}" : null;
    }
}
