<#
.SYNOPSIS
  Publishes the office agent as the installers robeem.Api hands out as "Download agent": one per platform.

.DESCRIPTION
  Builds src/robeem.Agent as a self-contained program (no .NET needed on the office computer) for each platform and puts the installer in
  the folder the Api reads (Agent:PackagesFolder, by default "agent-packages" next to the Api):

    win-x64, win-x86            robeem-agent-win-x64.msi, robeem-agent-win-x86.msi
                                (the WiX project installer/robeem.Agent.Installer.wixproj around the published agent; installs the
                                Windows service "RobeemAgent")
    linux-x64, linux-arm64      robeem-agent-linux-x64.tar.gz, robeem-agent-linux-arm64.tar.gz
                                (a folder robeem-agent/ with the agent, install.sh, uninstall.sh and the systemd unit; installer/linux)
    osx-x64, osx-arm64          robeem-agent-osx-x64.tar.gz, robeem-agent-osx-arm64.tar.gz
                                (the same with a launchd plist; installer/macos)

  An installer holds nothing of any tenant. The Api makes each download from it: a zip of the MSI and the agent.bin made for the tenant and
  the agent (Windows), or the .tar.gz with agent.bin put inside it (Linux and macOS). The installer imports agent.bin from beside itself.

  Needs the .NET SDK and NuGet access (the WiX toolset is a NuGet package, restored by the build). The MSIs are built on Windows only; the
  Linux and macOS archives need only the SDK and tar (included in Windows 10 and later). The agent is published for each platform from here;
  it can only be tried on that platform.

  Run from the repository root:   .\scripts\publish-agent.ps1
  One platform:                   .\scripts\publish-agent.ps1 -Platform win-x86
  Another folder:                 .\scripts\publish-agent.ps1 -Output D:\robeem\agent-packages
  Another version:                .\scripts\publish-agent.ps1 -Version 1.2.0   (three numbers; a newer one upgrades an installed agent)
#>
[CmdletBinding()]
param(
    [string]$Output = '',
    [string]$Configuration = 'Release',
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0',
    [ValidateSet('all', 'win-x64', 'win-x86', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string[]]$Platform = @('all')
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

# The folder the Api reads (Agent:PackagesFolder); worked out here, since $PSScriptRoot is not set yet in a parameter's default in Windows PowerShell 5.1.
if (-not $Output) { $Output = Join-Path $root 'src\robeem.Api\agent-packages' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('robeem-agent-' + [Guid]::NewGuid().ToString('N'))
$all = @('win-x64', 'win-x86', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')
$targets = if ($Platform -contains 'all') { $all } else { $Platform }

function Publish-Agent([string]$rid, [string]$into) {
    dotnet publish (Join-Path $root 'src\robeem.Agent\robeem.Agent.csproj') `
        -c $Configuration -r $rid --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None `
        -o $into
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid." }

    # Nothing of a tenant belongs in the installer: the Api writes agent.bin for each download.
    Get-ChildItem $into -Include 'agent.bin', 'agent.json', 'devices.local.json', 'web.config', '*.pdb' -Recurse | Remove-Item -Force
}

try {
    New-Item -ItemType Directory -Force $Output | Out-Null
    $out = (Resolve-Path $Output).Path

    foreach ($rid in $targets) {
        $published = Join-Path $work "$rid-published"
        Publish-Agent $rid $published

        if ($rid -like 'win-*') {
            $arch = $rid.Substring(4)
            $built = Join-Path $work "$rid-msi"

            # The installer project's intermediate folder is shared by every platform and its link step looks up to date after another
            # platform was built, so the MSI would never be made (MSB3030: obj\Release\robeem-agent-win-x86.msi was not found).
            $intermediate = Join-Path $root 'installer\obj\Release'
            if (Test-Path $intermediate) { Remove-Item $intermediate -Recurse -Force }

            dotnet build (Join-Path $root 'installer\robeem.Agent.Installer.wixproj') `
                -c $Configuration -p:AgentPublishDir=$published -p:AgentVersion=$Version -p:AgentPlatform=$arch -o $built
            if ($LASTEXITCODE -ne 0) { throw "dotnet build of the installer failed for $rid." }

            $name = "robeem-agent-$rid.msi"
            Copy-Item (Join-Path $built $name) (Join-Path $out $name) -Force
            Write-Host "Published $(Join-Path $out $name)"
        }
        else {
            # linux-* and osx-*: a folder robeem-agent/ with the program and its installer files, as one .tar.gz. The Api puts agent.bin in it
            # and sets the executable bits, so nothing here depends on this computer's file modes.
            $stage = Join-Path $work "$rid-stage"
            $folder = Join-Path $stage 'robeem-agent'
            New-Item -ItemType Directory -Force $folder | Out-Null
            Copy-Item (Join-Path $published 'robeem.Agent') $folder
            $source = if ($rid -like 'linux-*') { 'linux' } else { 'macos' }
            Copy-Item (Join-Path $root "installer\$source\*") $folder

            $name = "robeem-agent-$rid.tar.gz"
            $archive = Join-Path $out $name
            if (Test-Path $archive) { Remove-Item $archive -Force }
            tar -czf $archive -C $stage 'robeem-agent'
            if ($LASTEXITCODE -ne 0) { throw "tar failed for $rid." }
            Write-Host "Published $archive"
        }
    }
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}
