using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Configuration;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent;

/// <summary>
/// <c>robeem.Agent --import-config-beside &lt;installer&gt;</c>: run by the installer (the MSI, or <c>install.sh</c>) to put the
/// <c>agent.bin</c> of the downloaded package, which lies next to the installer, where the agent reads it. The token in it is a secret, so
/// the copy is sealed to this computer (Windows) and readable only by the system and administrators (Windows) or its owner (Linux and macOS).
/// The command line carries a path and never the token.
/// </summary>
public static class ConfigImport
{
    public const string Verb = "--import-config-beside";

    public const string FileName = AgentConfigProtection.FileName;

    /// <summary>The name of the plain-text configuration earlier packages carried. It is still read when it is all there is, and removed once an <c>agent.bin</c> is installed.</summary>
    public const string LegacyFileName = "agent.json";

    /// <summary>
    /// Imports <c>agent.bin</c> from the folder of <paramref name="installerPath"/> into <paramref name="installFolder"/>; the exit code.
    /// <paramref name="restrictAccess"/> is false only in tests, which cannot read back a file that is closed to everyone but the system.
    /// </summary>
    /// <returns>0 when a usable configuration is installed, 1 otherwise.</returns>
    public static int Run(string installerPath, string installFolder, TextWriter error, bool restrictAccess = true)
    {
        var target = Path.Combine(installFolder, FileName);
        var legacy = Path.Combine(installFolder, LegacyFileName);
        var source = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(installerPath)) ?? string.Empty, FileName);

        if (!File.Exists(source))
        {
            // A repair or a reinstall may run from a copy that has no package beside it: what is installed stays.
            if (File.Exists(target) || File.Exists(legacy))
            {
                return 0;
            }

            error.WriteLine($"{FileName} was not found next to the installer ({source}). Unzip the whole package, then run the installer from that folder.");
            return 1;
        }

        byte[] json;
        try
        {
            json = AgentConfigFile.ReadJson(source);
        }
        catch (InvalidDataException)
        {
            // The message of the exception is fixed and says nothing of the file.
            error.WriteLine($"{source} cannot be used: it is not an {FileName} made by robeem, or it was changed.");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"{source} cannot be read: {ex.Message}");
            return 1;
        }

        if (Problems(json) is { Count: > 0 } problems)
        {
            error.WriteLine($"{source} cannot be used: {string.Join(" ", problems)}");
            return 1;
        }

        Directory.CreateDirectory(installFolder);
        Write(target, AgentConfigFile.Seal(json, toThisComputer: restrictAccess), restrictAccess);

        // The plain-text copy of an earlier package holds the old token: it is not needed any more.
        if (File.Exists(legacy))
        {
            File.Delete(legacy);
        }

        return 0;
    }

    /// <summary>What is wrong with the configuration in <paramref name="json"/>; empty when it can be used.</summary>
    public static IReadOnlyList<string> Problems(byte[] json)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(json)).Build();
            return (configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new AgentOptions()).Validate();
        }
        catch (Exception)
        {
            // Whatever the JSON provider throws for a file that is not JSON: its message may quote the file, which holds a token.
            return ["It is not valid JSON."];
        }
    }

    private static void Write(string target, byte[] bytes, bool restrictAccess)
    {
        if (!restrictAccess)
        {
            File.WriteAllBytes(target, bytes);
        }
        else if (OperatingSystem.IsWindows())
        {
            WriteRestricted(target, bytes);
        }
        else
        {
            WritePrivate(target, bytes);
        }
    }

    // Created with the restriction already in place, so the token is never readable by anyone else, not even for an instant.
    [SupportedOSPlatform("windows")]
    private static void WriteRestricted(string target, byte[] bytes)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));

        if (File.Exists(target))
        {
            File.Delete(target);
        }

        using var stream = FileSystemAclExtensions.Create(new FileInfo(target), FileMode.CreateNew, FileSystemRights.WriteData, FileShare.None, 4096, FileOptions.None, security);
        stream.Write(bytes);
    }

    // Linux and macOS: created readable and writable by its owner (the installer runs as root) and nobody else.
    [UnsupportedOSPlatform("windows")]
    private static void WritePrivate(string target, byte[] bytes)
    {
        if (File.Exists(target))
        {
            File.Delete(target);
        }

        using var stream = new FileStream(target, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        stream.Write(bytes);
    }
}
