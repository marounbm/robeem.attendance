using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using robeem.Application.Attendance;

namespace robeem.Api.Attendance.Agents;

/// <summary>
/// Makes the zip an administrator downloads: the published agent, with the one file that makes it this tenant's agent
/// (<c>agent.json</c>: the address to call, the tenant, the agent's key and its token) and the scripts that install it as a service.
/// </summary>
public sealed class AgentPackageBuilder
{
    private const string InstallScript = """
        #Requires -RunAsAdministrator
        $ErrorActionPreference = 'Stop'
        $name = 'RobeemAgent'
        $dir = Join-Path $env:ProgramFiles 'Robeem Agent'

        if (Get-Service $name -ErrorAction SilentlyContinue) {
            Stop-Service $name -Force
            sc.exe delete $name | Out-Null
            Start-Sleep -Seconds 2
        }

        New-Item -ItemType Directory -Force $dir | Out-Null
        Get-ChildItem $PSScriptRoot -Exclude 'install.ps1','uninstall.ps1' | Copy-Item -Destination $dir -Recurse -Force

        # agent.json holds the token: only the system and administrators may read it.
        icacls (Join-Path $dir 'agent.json') /inheritance:r /grant:r 'SYSTEM:(F)' 'Administrators:(F)' | Out-Null

        New-Service -Name $name -BinaryPathName ('"' + (Join-Path $dir 'robeem.Agent.exe') + '"') `
            -DisplayName 'Robeem Attendance Agent' -StartupType Automatic `
            -Description 'Reads attendance machines on this network and sends their punches to robeem.' | Out-Null
        sc.exe failure $name reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
        Start-Service $name
        Write-Host "Installed. Status page: http://127.0.0.1:5199/"
        """;

    private const string UninstallScript = """
        #Requires -RunAsAdministrator
        $ErrorActionPreference = 'Stop'
        $name = 'RobeemAgent'
        if (Get-Service $name -ErrorAction SilentlyContinue) {
            Stop-Service $name -Force
            sc.exe delete $name | Out-Null
        }
        Remove-Item (Join-Path $env:ProgramFiles 'Robeem Agent') -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Removed. The queue in $env:ProgramData\Robeem Agent was kept."
        """;

    private readonly AgentPackageOptions _options;
    private readonly IHostEnvironment _environment;

    public AgentPackageBuilder(IOptions<AgentPackageOptions> options, IHostEnvironment environment)
    {
        _options = options.Value;
        _environment = environment;
    }

    /// <summary>The published agent archive, or null when this server has none.</summary>
    public string? FindArchive()
    {
        var folder = Path.IsPathRooted(_options.PackagesFolder) ? _options.PackagesFolder : Path.Combine(_environment.ContentRootPath, _options.PackagesFolder);
        var path = Path.Combine(folder, AgentPackageOptions.ArchiveName);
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

    public byte[] Build(string archivePath, string apiBaseUrl, string tenantId, AgentCredentials agent)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        using (var published = ZipFile.OpenRead(archivePath))
        {
            foreach (var entry in published.Entries.Where(e => e.Length > 0 && !IsOurs(e.FullName)))
            {
                var copy = zip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using var from = entry.Open();
                using var to = copy.Open();
                from.CopyTo(to);
            }

            Add(zip, "agent.json", JsonSerializer.Serialize(
                new { Agent = new { BaseUrl = apiBaseUrl, TenantId = tenantId, agent.AgentKey, agent.Token, agent.Name } },
                new JsonSerializerOptions { WriteIndented = true }));
            Add(zip, "install.ps1", InstallScript);
            Add(zip, "uninstall.ps1", UninstallScript);
            Add(zip, "README.txt", Readme(agent.Name, apiBaseUrl, tenantId));
        }

        return output.ToArray();
    }

    // The package carries its own configuration and scripts; whatever the published archive has under these names is not used.
    private static bool IsOurs(string name) => name is "agent.json" or "install.ps1" or "uninstall.ps1" or "README.txt";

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
          1. Unzip this package.
          2. Open PowerShell as Administrator in the folder and run:  .\install.ps1
          3. Open http://127.0.0.1:5199/ on that computer to see the machines, their last extraction
             and how many punches were taken.

        The machines are added and changed on the Devices screen of robeem, not here.
        Uninstall:  .\uninstall.ps1   (the agent's queue in %ProgramData%\Robeem Agent is kept.)
        """;
}
