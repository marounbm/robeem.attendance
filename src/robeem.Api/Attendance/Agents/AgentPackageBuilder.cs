using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using robeem.Application.Attendance;

namespace robeem.Api.Attendance.Agents;

/// <summary>
/// Makes the zip an administrator downloads: the published installer (an MSI that installs the agent as a Windows service), with the one
/// file that makes it this tenant's agent (<c>agent.json</c>: the address to call, the tenant, the agent's key and its token). The installer
/// copies that file from beside itself, so the package has to be unzipped before the installer is run.
/// </summary>
public sealed class AgentPackageBuilder
{
    private readonly AgentPackageOptions _options;
    private readonly IHostEnvironment _environment;

    public AgentPackageBuilder(IOptions<AgentPackageOptions> options, IHostEnvironment environment)
    {
        _options = options.Value;
        _environment = environment;
    }

    /// <summary>The published agent installer, or null when this server has none.</summary>
    public string? FindInstaller()
    {
        var folder = Path.IsPathRooted(_options.PackagesFolder) ? _options.PackagesFolder : Path.Combine(_environment.ContentRootPath, _options.PackagesFolder);
        var path = Path.Combine(folder, AgentPackageOptions.InstallerName);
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

    public byte[] Build(string installerPath, string apiBaseUrl, string tenantId, AgentCredentials agent)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            // An MSI is compressed already.
            var installer = zip.CreateEntry(AgentPackageOptions.InstallerName, CompressionLevel.NoCompression);
            using (var from = File.OpenRead(installerPath))
            using (var to = installer.Open())
            {
                from.CopyTo(to);
            }

            Add(zip, "agent.json", JsonSerializer.Serialize(
                new { Agent = new { BaseUrl = apiBaseUrl, TenantId = tenantId, agent.AgentKey, agent.Token, agent.Name } },
                new JsonSerializerOptions { WriteIndented = true }));
            Add(zip, "README.txt", Readme(agent.Name, apiBaseUrl, tenantId));
        }

        return output.ToArray();
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.Write(text.ReplaceLineEndings("\r\n"));
    }

    private static string Readme(string name, string apiBaseUrl, string tenantId) => $"""
        Robeem attendance agent - {name}

        This package is made for tenant '{tenantId}' and talks to {apiBaseUrl}. agent.json holds the
        agent's token: keep the folder private, and do not copy it to another computer. Download a new
        package from the Agents screen if you need another agent; a new package for the same agent
        replaces its token, and the old one stops working.

        Install (Windows, on a computer that can reach the punch machines):
          1. Unzip this package (all of it: the installer reads agent.json from beside itself).
          2. Double-click {AgentPackageOptions.InstallerName} and accept the administrator prompt.
             Silent, from an administrator prompt in the folder:  msiexec /i {AgentPackageOptions.InstallerName} /qn
          3. Open http://127.0.0.1:5199/ on that computer to see the machines, their last extraction
             and how many punches were taken.

        The machines are added and changed on the Devices screen of robeem, not here.
        Update: run the newer installer with a package's agent.json beside it; it replaces the old version.
        Uninstall: Settings > Apps > Robeem Attendance Agent > Uninstall (the agent's queue in
        %ProgramData%\Robeem Agent is kept).
        """;
}
