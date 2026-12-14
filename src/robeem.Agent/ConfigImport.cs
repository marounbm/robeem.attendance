using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Configuration;
using robeem.Agent.Instances;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent;

/// <summary>
/// <c>robeem.Agent --import-config-beside &lt;installer&gt;</c>: run by the installer (the MSI, or <c>install.sh</c>) to put the
/// <c>agent.bin</c> of the downloaded package, which lies next to the installer, where the agent reads it. The token in it is a secret, so
/// the copy is sealed to this computer (Windows) and readable only by the system and administrators (Windows) or its owner (Linux and macOS).
/// The command line carries a path and never the token.
/// </summary>
/// <remarks>
/// On Windows a package of <i>another</i> agent than the one installed here becomes an additional instance (its own service, folder and status
/// port, see <see cref="InstanceInstaller"/>) instead of replacing the first agent's configuration. A package of the same agent replaces it.
/// </remarks>
public static class ConfigImport
{
    public const string Verb = "--import-config-beside";

    public const string FileName = AgentConfigProtection.FileName;

    /// <summary>The name of the plain-text configuration earlier packages carried. It is still read when it is all there is, and removed once an <c>agent.bin</c> is installed.</summary>
    public const string LegacyFileName = "agent.json";

    /// <summary>
    /// Imports <c>agent.bin</c> from the folder of <paramref name="installerPath"/> into <paramref name="installFolder"/>, or, for another agent's
    /// package on a computer that already has an agent, as an additional instance; the exit code.
    /// <paramref name="restrictAccess"/> is false only in tests, which cannot read back a file that is closed to everyone but the system.
    /// </summary>
    /// <param name="installerPath">The installer; the package's <c>agent.bin</c> lies beside it.</param>
    /// <param name="installFolder">Where the program, and the default agent's configuration, are.</param>
    /// <param name="error">Where a failure is said. Never the token.</param>
    /// <param name="restrictAccess">False only in tests.</param>
    /// <param name="instances">Null: there is one agent per computer (Linux, macOS), and a package always replaces it.</param>
    /// <returns>0 when a usable configuration is installed, 1 otherwise.</returns>
    public static int Run(string installerPath, string installFolder, TextWriter error, bool restrictAccess = true, InstanceInstaller? instances = null)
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

        if (instances is not null && IsAnotherAgentThanTheInstalled(json, target, legacy))
        {
            return AddInstance(json, source, instances, error);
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

    /// <summary>
    /// Whether <paramref name="json"/> is the configuration of another agent than the default one installed in this folder. When nothing is
    /// installed, or the installed configuration or the package names no key to compare, it is not: the package becomes the default agent, as before.
    /// </summary>
    public static bool IsAnotherAgentThanTheInstalled(byte[] json, string installedBin, string installedLegacy)
    {
        var packageKey = AgentInstances.KeyOf(json);
        var installedKey = InstalledKey(installedBin, installedLegacy);
        return packageKey is not null && installedKey is not null && !string.Equals(packageKey, installedKey, StringComparison.Ordinal);
    }

    // Written for the instance installer too: the same restrictions on who can read a token.
    internal static void Write(string target, byte[] bytes, bool restrictAccess)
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

    private static int AddInstance(byte[] json, string source, InstanceInstaller instances, TextWriter error)
    {
        if (!AgentInstances.IsValidKey(AgentInstances.KeyOf(json)))
        {
            error.WriteLine($"{source} cannot be added as another agent: its agent key is not 1 to {AgentInstances.MaxKeyLength} lower-case letters and digits.");
            return 1;
        }

        try
        {
            // The installer starts every instance at its end, after the program is in place; one run by hand starts it itself.
            instances.AddOrReplace(json, start: false);
            return 0;
        }
        catch (Exception ex) when (ex is ServiceRegistrarException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine($"The agent in {source} could not be added next to the one installed: {ex.Message}");
            return 1;
        }
    }

    // The agent key of the default agent's configuration; null when none is installed or its key cannot be read.
    private static string? InstalledKey(string installedBin, string installedLegacy)
    {
        try
        {
            if (File.Exists(installedBin))
            {
                return AgentInstances.KeyOf(AgentConfigFile.ReadJson(installedBin));
            }

            return File.Exists(installedLegacy) ? AgentInstances.KeyOf(File.ReadAllBytes(installedLegacy)) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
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
