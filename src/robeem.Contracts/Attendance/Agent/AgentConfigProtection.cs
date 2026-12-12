using System.Security.Cryptography;
using System.Text;

namespace robeem.Contracts.Attendance.Agent;

/// <summary>
/// The format of the <c>agent.bin</c> in a downloaded package: the agent's configuration (address, tenant, key and token) as AES-256-GCM
/// ciphertext, so the token is not readable text in a zip, an e-mail or a folder. The Api writes it and the agent reads it, so both use this
/// one class.
/// </summary>
/// <remarks>
/// The key is compiled into the agent: the agent has to open the file with no help from a person. That keeps the token unreadable to
/// anyone who opens the package, but it does not stop someone who takes the agent apart. At install the agent writes its own copy sealed
/// to the computer instead (Windows: the machine's data protection), so what stays on the office computer does not rely on this key.
/// </remarks>
public static class AgentConfigProtection
{
    /// <summary>The file name of the protected configuration inside a package, and of the copy the installer makes.</summary>
    public const string FileName = "agent.bin";

    /// <summary>The words every failure to open a file carries. It never says more: not what was in the file, not what was wrong with it.</summary>
    public const string CannotOpen = "The configuration file is not a valid agent.bin.";

    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string KeyHex = "c65fcf7c6bf5aa44e89729327e137b772dd1545b91c7d9d092f816a95a1537aa";

    private static readonly byte[] AssociatedData = Encoding.ASCII.GetBytes("robeem-agent-config-v1");

    /// <summary>Gets the first four bytes of a package's configuration: <c>RBMC</c>.</summary>
    public static ReadOnlySpan<byte> PackageMagic => "RBMC"u8;

    /// <summary>Gets a value indicating whether <paramref name="bytes"/> starts like a package's configuration.</summary>
    public static bool IsPackageFormat(ReadOnlySpan<byte> bytes) => bytes.StartsWith(PackageMagic);

    /// <summary>Seals <paramref name="json"/> for a package.</summary>
    public static byte[] Protect(byte[] json)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[json.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(Key(), TagSize))
        {
            aes.Encrypt(nonce, json, cipher, tag, AssociatedData);
        }

        var result = new byte[PackageMagic.Length + 1 + NonceSize + TagSize + cipher.Length];
        var at = 0;
        PackageMagic.CopyTo(result.AsSpan(at));
        at += PackageMagic.Length;
        result[at++] = Version;
        nonce.CopyTo(result, at);
        at += NonceSize;
        tag.CopyTo(result, at);
        at += TagSize;
        cipher.CopyTo(result, at);
        return result;
    }

    /// <summary>Opens what <see cref="Protect"/> sealed.</summary>
    /// <exception cref="InvalidDataException">The file is not a package configuration, or was changed. The message is always <see cref="CannotOpen"/>.</exception>
    public static byte[] Unprotect(byte[] bytes)
    {
        var header = PackageMagic.Length + 1 + NonceSize + TagSize;
        if (bytes.Length < header || !IsPackageFormat(bytes) || bytes[PackageMagic.Length] != Version)
        {
            throw new InvalidDataException(CannotOpen);
        }

        try
        {
            var at = PackageMagic.Length + 1;
            var nonce = bytes.AsSpan(at, NonceSize);
            var tag = bytes.AsSpan(at + NonceSize, TagSize);
            var cipher = bytes.AsSpan(header);
            var json = new byte[cipher.Length];
            using var aes = new AesGcm(Key(), TagSize);
            aes.Decrypt(nonce, cipher, tag, json, AssociatedData);
            return json;
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException(CannotOpen);
        }
    }

    private static byte[] Key() => Convert.FromHexString(KeyHex);
}
