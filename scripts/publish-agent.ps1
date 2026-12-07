<#
.SYNOPSIS
  Publishes the office agent as the archive robeem.Api hands out as "Download agent".

.DESCRIPTION
  Builds src/robeem.Agent as a self-contained Windows x64 program (no .NET needed on the office computer) and zips it as
  robeem-agent-win-x64.zip into the folder the Api reads (Agent:PackagesFolder, by default "agent-packages" next to the Api).
  The Api adds agent.json (the tenant, the agent and its token) and the install scripts to a copy of it for each download, so
  the archive made here holds nothing of any tenant.

  Run from the repository root:   .\scripts\publish-agent.ps1
  Another folder:                 .\scripts\publish-agent.ps1 -Output D:\robeem\agent-packages
#>
[CmdletBinding()]
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\src\robeem.Api\agent-packages'),
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$work = Join-Path ([IO.Path]::GetTempPath()) ('robeem-agent-' + [Guid]::NewGuid().ToString('N'))

try {
    dotnet publish (Join-Path $root 'src\robeem.Agent\robeem.Agent.csproj') `
        -c $Configuration -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None `
        -o $work
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    # Nothing of a tenant belongs in the archive: the Api writes agent.json for each download.
    Get-ChildItem $work -Include 'agent.json', 'devices.local.json', 'web.config', '*.pdb' -Recurse | Remove-Item -Force

    New-Item -ItemType Directory -Force $Output | Out-Null
    $archive = Join-Path (Resolve-Path $Output) 'robeem-agent-win-x64.zip'
    if (Test-Path $archive) { Remove-Item $archive -Force }
    Compress-Archive -Path (Join-Path $work '*') -DestinationPath $archive
    Write-Host "Published $archive"
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}
