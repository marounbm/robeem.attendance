using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent;

/// <summary>
/// Reads and writes the agent's own copy of its configuration, <c>agent.bin</c>, in the install folder. A file made by the server (a package's)
/// is opened with <see cref="AgentConfigProtection"/>. The copy the installer makes is sealed to this computer instead (Windows: the machine's
/// data protection, so only this computer can open it), so what stays here does not rest on the key compiled into every agent.
/// </summary>
public static class AgentConfigFile
{
    /// <summary>The first four bytes of a copy sealed to this computer: <c>RBMD</c>.</summary>
    public static readonly byte[] MachineMagic = "RBMD"u8.ToArray();

    private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("robeem-agent-config-v1");

    /// <summary>The configuration JSON in the file at <paramref name="path"/>, whichever way it was sealed.</summary>
    /// <exception cref="InvalidDataException">The file cannot be opened here. The message never says more than <see cref="AgentConfigProtection.CannotOpen"/>.</exception>
    public static byte[] ReadJson(string path) => Open(File.ReadAllBytes(path));

    /// <summary>The configuration JSON in <paramref name="bytes"/>, whichever way it was sealed.</summary>
    public static byte[] Open(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(MachineMagic))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new InvalidDataException(AgentConfigProtection.CannotOpen);
            }

            return UnsealForThisComputer(bytes);
        }

        return AgentConfigProtection.Unprotect(bytes);
    }

    /// <summary>The bytes to keep in the install folder for <paramref name="json"/>: sealed to this computer on Windows, else sealed as a package's.</summary>
    public static byte[] Seal(byte[] json, bool toThisComputer) =>
        toThisComputer && OperatingSystem.IsWindows() ? SealForThisComputer(json) : AgentConfigProtection.Protect(json);

    [SupportedOSPlatform("windows")]
    private static byte[] SealForThisComputer(byte[] json)
    {
        var sealedBytes = ProtectedData.Protect(json, Entropy, DataProtectionScope.LocalMachine);
        return [.. MachineMagic, .. sealedBytes];
    }

    [SupportedOSPlatform("windows")]
    private static byte[] UnsealForThisComputer(byte[] bytes)
    {
        try
        {
            return ProtectedData.Unprotect(bytes[MachineMagic.Length..], Entropy, DataProtectionScope.LocalMachine);
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException(AgentConfigProtection.CannotOpen);
        }
    }
}
