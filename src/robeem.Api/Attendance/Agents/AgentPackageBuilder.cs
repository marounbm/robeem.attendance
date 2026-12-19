using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Options;
using robeem.Application.Attendance;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Api.Attendance.Agents;

/// <summary>
/// Makes what an administrator downloads for an agent: the published installer of the chosen platform, with the one file that makes it
/// this tenant's agent, <c>agent.bin</c> (the address to call, the tenant, the agent's key and its token, sealed by
/// <see cref="AgentConfigProtection"/> so the token is not readable text). For Windows that is a zip of the MSI and <c>agent.bin</c>, which
/// the MSI reads from beside itself. For Linux and macOS it is the published <c>.tar.gz</c> with <c>agent.bin</c> put inside, next to
/// <c>install.sh</c>, which reads it from there.
/// </summary>
public sealed class AgentPackageBuilder
{
    private const UnixFileMode ExecutableMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    // The section of agent.bin the agent reads share sign-ins from (robeem.Agent.Sync.ShareCredentialSet.SectionName; the Api does not reference the agent).
    private const string ShareSection = "Shares";

    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // Files of a published tar.gz that must be runnable on the computer it is unpacked on, whatever the computer that made the archive lost.
    private static readonly string[] Executables = ["robeem.Agent", "install.sh", "uninstall.sh"];

    private readonly AgentPackageOptions _options;
    private readonly IHostEnvironment _environment;

    public AgentPackageBuilder(IOptions<AgentPackageOptions> options, IHostEnvironment environment)
    {
        _options = options.Value;
        _environment = environment;
    }

    /// <summary>The published installer of <paramref name="platform"/>, or null when this server has none.</summary>
    public string? FindInstaller(AgentPlatform platform)
    {
        var folder = Path.IsPathRooted(_options.PackagesFolder) ? _options.PackagesFolder : Path.Combine(_environment.ContentRootPath, _options.PackagesFolder);
        var path = Path.Combine(folder, platform.InstallerFile);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The address the agent is told to call, or null when it would be an unprotected one outside Development.</summary>
    public string? ApiBaseUrl(HttpRequest request)
    {
        var configured = _options.PublicApiBaseUrl.Trim();
        var baseUrl = (configured.Length > 0 ? configured : $"{request.Scheme}://{request.Host}").TrimEnd('/');
        var isHttps = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return isHttps || _environment.IsDevelopment() ? baseUrl : null;
    }

    /// <summary>
    /// The sealed <c>agent.bin</c> alone, for an agent that is already installed: its file is replaced by this one and the service restarted.
    /// It carries a new token (the token is never stored, so the old one cannot be put in again).
    /// </summary>
    public AgentPackage BuildConfiguration(string apiBaseUrl, string tenantId, AgentCredentials agent, IReadOnlyList<AgentShareSecret> shares) =>
        new(Seal(apiBaseUrl, tenantId, agent, shares), "application/octet-stream", AgentConfigProtection.FileName);

    public AgentPackage Build(AgentPlatform platform, string installerPath, string apiBaseUrl, string tenantId, AgentCredentials agent, IReadOnlyList<AgentShareSecret> shares)
    {
        var config = Seal(apiBaseUrl, tenantId, agent, shares);
        var baseName = $"robeem-agent-{tenantId}-{agent.AgentKey}-{platform.Key}";

        return platform.Kind == AgentInstallerKind.Msi
            ? new AgentPackage(BuildZip(platform, installerPath, config), "application/zip", $"{baseName}.zip")
            : new AgentPackage(BuildTarGz(installerPath, config), "application/gzip", $"{baseName}.tar.gz");
    }

    // The configuration is sealed so the token and the share passwords are not readable text. "Shares" is keyed by the folder's device id.
    private static byte[] Seal(string apiBaseUrl, string tenantId, AgentCredentials agent, IReadOnlyList<AgentShareSecret> shares)
    {
        var configuration = new Dictionary<string, object>
        {
            ["Agent"] = new { BaseUrl = apiBaseUrl, TenantId = tenantId, agent.AgentKey, agent.Token, agent.Name },
        };
        if (shares.Count > 0)
        {
            configuration[ShareSection] = shares.ToDictionary(s => s.ExternalDeviceId, s => new { s.UserName, s.Password }, StringComparer.OrdinalIgnoreCase);
        }

        return AgentConfigProtection.Protect(JsonSerializer.SerializeToUtf8Bytes(configuration, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static byte[] BuildZip(AgentPlatform platform, string installerPath, byte[] config)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            // An MSI is compressed already.
            var installer = zip.CreateEntry(platform.InstallerFile, CompressionLevel.NoCompression);
            using (var from = File.OpenRead(installerPath))
            using (var to = installer.Open())
            {
                from.CopyTo(to);
            }

            var entry = zip.CreateEntry(AgentConfigProtection.FileName, CompressionLevel.NoCompression);
            using var stream = entry.Open();
            stream.Write(config);
        }

        return output.ToArray();
    }

    // The published archive is copied entry by entry (it is not read whole into memory) with agent.bin added next to install.sh.
    private static byte[] BuildTarGz(string archivePath, byte[] config)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        using (var input = File.OpenRead(archivePath))
        using (var unzip = new GZipStream(input, CompressionMode.Decompress))
        using (var reader = new TarReader(unzip))
        {
            var folder = string.Empty;
            while (reader.GetNextEntry() is { } entry)
            {
                if (entry.EntryType != TarEntryType.RegularFile)
                {
                    writer.WriteEntry(entry);
                    continue;
                }

                var name = entry.Name.Replace('\\', '/');
                var leaf = name[(name.LastIndexOf('/') + 1)..];
                if (leaf == "install.sh")
                {
                    folder = name[..(name.Length - leaf.Length)];
                }

                // The writer needs the size of a file before it writes it, which a stream read out of a compressed archive cannot say:
                // the file is held (one at a time) and written from memory.
                var content = new MemoryStream();
                entry.DataStream?.CopyTo(content);
                content.Position = 0;
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    Mode = Array.IndexOf(Executables, leaf) >= 0 ? ExecutableMode : entry.Mode,
                    ModificationTime = entry.ModificationTime,
                    DataStream = content,
                });
            }

            var bin = new PaxTarEntry(TarEntryType.RegularFile, folder + AgentConfigProtection.FileName)
            {
                Mode = PrivateFileMode,
                DataStream = new MemoryStream(config),
            };
            writer.WriteEntry(bin);
        }

        return output.ToArray();
    }
}
