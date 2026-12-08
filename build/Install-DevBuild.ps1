#Requires -Version 7.0
<#
.SYNOPSIS
    Copies the locally built plugin into a SimHub install for testing.

.DESCRIPTION
    Copies the Release build of the plugin assemblies and their .pdb files (so errors in SimHub's
    log carry line numbers) into the SimHub folder, publishes the radar data builder (one .exe, as the
    release zip has it) and copies it there too, and the example dashboards in examples/dashboards
    into SimHub's DashTemplates. Refuses to run while SimHub is open, because SimHub locks loaded
    plugin assemblies.

.PARAMETER SimHubPath
    SimHub install folder. Defaults to the folder SimHub records in the registry.

.EXAMPLE
    dotnet build -c Release; ./build/Install-DevBuild.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $SimHubPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$output = Join-Path $repoRoot 'src/DevDogs.TruckSimulator/bin/Release/net48'

if (-not $SimHubPath) {
    $SimHubPath = (Get-ItemProperty -Path 'HKCU:\Software\SimHub' -Name 'InstallDirectory' -ErrorAction SilentlyContinue).InstallDirectory
}
if (-not $SimHubPath -or -not (Test-Path (Join-Path $SimHubPath 'SimHubWPF.exe'))) {
    throw "SimHub not found. Pass -SimHubPath <folder containing SimHubWPF.exe>."
}
if (Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue) {
    throw 'SimHub is running. Close it first; it locks loaded plugin assemblies.'
}
if (-not (Test-Path (Join-Path $output 'DevDogs.TruckSimulator.dll'))) {
    throw "No Release build at $output. Run 'dotnet build -c Release' first."
}

$files = @(
    'DevDogs.TruckSimulator.dll',
    'DevDogs.TruckSimulator.pdb',
    'DevDogs.TruckSimulator.Core.dll',
    'DevDogs.TruckSimulator.Core.pdb'
)

foreach ($file in $files) {
    $source = Join-Path $output $file
    if ($PSCmdlet.ShouldProcess((Join-Path $SimHubPath $file), 'Copy')) {
        Copy-Item -LiteralPath $source -Destination $SimHubPath -Force
        [PSCustomObject]@{
            File        = $file
            Destination = $SimHubPath
            Size        = (Get-Item -LiteralPath $source).Length
        }
    }
}

$builderProject = Join-Path $repoRoot 'src/DevDogs.TruckSimulator.DataBuilder/DevDogs.TruckSimulator.DataBuilder.csproj'
$builderOut = Join-Path $repoRoot 'artifacts/builder/dev'
$builder = 'DevDogs.TruckSimulator.DataBuilder.exe'
if ($PSCmdlet.ShouldProcess((Join-Path $SimHubPath $builder), 'Publish and copy')) {
    dotnet publish $builderProject -c Release -o $builderOut | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of the radar data builder failed ($LASTEXITCODE)" }
    Copy-Item -LiteralPath (Join-Path $builderOut $builder) -Destination $SimHubPath -Force
    [PSCustomObject]@{
        File        = $builder
        Destination = $SimHubPath
        Size        = (Get-Item -LiteralPath (Join-Path $builderOut $builder)).Length
    }
}

$dashboards = Join-Path $repoRoot 'examples/dashboards'
foreach ($dashboard in Get-ChildItem -LiteralPath $dashboards -Directory -ErrorAction SilentlyContinue) {
    $target = Join-Path $SimHubPath "DashTemplates/$($dashboard.Name)"
    if ($PSCmdlet.ShouldProcess($target, 'Copy dashboard')) {
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Copy-Item -Path (Join-Path $dashboard.FullName '*') -Destination $target -Force
        [PSCustomObject]@{
            File        = $dashboard.Name
            Destination = $target
            Size        = (Get-ChildItem -LiteralPath $dashboard.FullName -File | Measure-Object -Property Length -Sum).Sum
        }
    }
}
