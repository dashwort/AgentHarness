# Build matching packages from sibling checkouts without publishing them.
[CmdletBinding()]
param(
    [string]$Repositories = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
)

$ErrorActionPreference = 'Stop'
$runtime = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$work = [IO.Directory]::CreateTempSubdirectory('HarnessVerification-')
$feed = $work.CreateSubdirectory('feed').FullName
$cache = $work.CreateSubdirectory('packages').FullName
$configPath = Join-Path $work.FullName 'NuGet.Config'
[xml]$config = Get-Content -LiteralPath (Join-Path $runtime 'NuGet.Config') -Raw
$config.configuration.packageSources.add.Where({ $_.key -eq 'github' })[0].value = $feed
$config.Save($configPath)

function Invoke-HarnessBuildStep([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Failed in $PWD running dotnet $Arguments"
    }
}

function Test-HarnessCheckout([string]$Folder, [switch]$Pack) {
    Push-Location -LiteralPath $Folder
    try {
        $common = @('-c', 'Release', '-m:1', "-p:RestorePackagesPath=$cache", '-p:PublicRelease=true')
        Invoke-HarnessBuildStep (@('build', "-p:RestoreConfigFile=$configPath") + $common)
        Invoke-HarnessBuildStep (@('test', '--no-build') + $common)
        if ($Pack) {
            Invoke-HarnessBuildStep (@('pack', '--no-build', '-o', $feed) + $common)
        }
    }
    finally {
        Pop-Location
    }
}

Write-Host "Verification output in $($work.FullName)"
Test-HarnessCheckout (Join-Path $Repositories 'DotNetStyle') -Pack
Test-HarnessCheckout $runtime -Pack
& (Join-Path $PSScriptRoot 'test-packages.ps1') -FeedPath $feed
foreach ($name in 'AgentHarness.Desktop', 'AgentHarness.Evaluation') {
    Test-HarnessCheckout (Join-Path $Repositories $name)
}
