# Exercise the same candidate packages as an embedded host.
param([Parameter(Mandatory)][string]$FeedPath, [switch]$CheckpointsOnly)
$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path -LiteralPath $FeedPath).Path
$packages = @(Get-ChildItem -LiteralPath $feed -Filter 'AgentHarness.Adapters.*.nupkg')
if ($packages.Count -ne 1) { throw 'Expected one adapters package in the feed.' }
$version = $packages[0].BaseName.Substring('AgentHarness.Adapters.'.Length)
Write-Host "Measuring AgentHarness.Adapters $version"
$sample = [IO.Directory]::CreateTempSubdirectory('HarnessMeasurement-')
Copy-Item -LiteralPath "$PSScriptRoot/../global.json" -Destination $sample.FullName
Push-Location -LiteralPath $sample.FullName
try {
    dotnet new console --name Measure --output . --framework net10.0 --no-restore
    if ($LASTEXITCODE) { throw 'Could not create the measurement project.' }
    Copy-Item -LiteralPath "$PSScriptRoot/measure-checkpoints.cs" -Destination Program.cs -Force
    dotnet add package AgentHarness.Adapters --version "[$version]" --no-restore
    if ($LASTEXITCODE) { throw 'Could not reference the adapters.' }
    [xml]$config = Get-Content -LiteralPath "$PSScriptRoot/../NuGet.Config" -Raw
    $config.configuration.packageSources.add.Where({ $_.key -eq 'github' })[0].value = $feed
    $config.Save((Join-Path $sample.FullName 'NuGet.Config'))
    dotnet restore --packages ./obj/packages --configfile ./NuGet.Config
    if ($LASTEXITCODE) { throw 'Could not restore the candidate packages.' }
    $options = @()
    if ($CheckpointsOnly) { $options += '--checkpoints-only' }
    dotnet run -c Release --no-restore -- @options
    if ($LASTEXITCODE) { throw 'Measurement failed.' }
}
finally {
    Pop-Location
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if ($sample.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator($temp) -and $sample.Name.StartsWith('HarnessMeasurement-')) {
        Remove-Item -LiteralPath $sample.FullName -Recurse -Force
    }
}
