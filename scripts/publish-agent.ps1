<#
.SYNOPSIS
  Publishes the office agent as the MSI installer robeem.Api hands out as "Download agent".

.DESCRIPTION
  Builds src/robeem.Agent as a self-contained Windows x64 program (no .NET needed on the office computer), then builds the WiX project
  installer/robeem.Agent.Installer.wixproj around it into robeem-agent-win-x64.msi, in the folder the Api reads (Agent:PackagesFolder, by
  default "agent-packages" next to the Api). The MSI installs the Windows service "RobeemAgent" and removes it again; it holds nothing of
  any tenant. The Api puts the MSI in a zip with the agent.json (the tenant, the agent and its token) made for each download, and the MSI
  copies that file from beside itself while it installs.

  Needs the .NET SDK and NuGet access (the WiX toolset is a NuGet package, restored by the build). Windows only.

  Run from the repository root:   .\scripts\publish-agent.ps1
  Another folder:                 .\scripts\publish-agent.ps1 -Output D:\robeem\agent-packages
  Another version:                .\scripts\publish-agent.ps1 -Version 1.2.0   (three numbers; a newer one upgrades an installed agent)
#>
[CmdletBinding()]
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\src\robeem.Api\agent-packages'),
    [string]$Configuration = 'Release',
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$work = Join-Path ([IO.Path]::GetTempPath()) ('robeem-agent-' + [Guid]::NewGuid().ToString('N'))
$published = Join-Path $work 'published'
$built = Join-Path $work 'msi'

try {
    dotnet publish (Join-Path $root 'src\robeem.Agent\robeem.Agent.csproj') `
        -c $Configuration -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None `
        -o $published
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    # Nothing of a tenant belongs in the installer: the Api writes agent.json for each download.
    Get-ChildItem $published -Include 'agent.json', 'devices.local.json', 'web.config', '*.pdb' -Recurse | Remove-Item -Force

    dotnet build (Join-Path $root 'installer\robeem.Agent.Installer.wixproj') `
        -c $Configuration -p:AgentPublishDir=$published -p:AgentVersion=$Version -o $built
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build of the installer failed.' }

    New-Item -ItemType Directory -Force $Output | Out-Null
    $installer = Join-Path (Resolve-Path $Output) 'robeem-agent-win-x64.msi'
    Copy-Item (Join-Path $built 'robeem-agent-win-x64.msi') $installer -Force
    Write-Host "Published $installer"
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}
