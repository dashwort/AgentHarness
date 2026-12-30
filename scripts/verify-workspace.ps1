# Build matching packages from sibling checkouts without publishing them.
[CmdletBinding()]
param(
    [string]$Repositories = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$CandidateDirectory,
    [switch]$Locked,
    [hashtable]$ExpectedRevisions = @{},
    [switch]$PreflightOnly,
    [switch]$ReleaseChecks
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'workspace-contract.ps1')

$runtime = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$Repositories = (Resolve-Path -LiteralPath $Repositories).Path
$names = @('DotNetStyle','AgentHarness','AgentHarness.Desktop','AgentHarness.Evaluation')
$sources = [ordered]@{}
$revisions = [ordered]@{}
if (($Locked -or $ReleaseChecks) -and (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64')) {
    throw 'Coordinated release builds require Windows x64 and PowerShell 7.'
}
if ($CandidateDirectory) {
    $CandidateDirectory = [IO.Path]::GetFullPath($CandidateDirectory)
    if (Test-Path -LiteralPath $CandidateDirectory) { throw 'Choose a fresh candidate output directory.' }
}
foreach ($key in $ExpectedRevisions.Keys) {
    if ($key -notin $names) { throw "Unknown checkout $key" }
}
foreach ($name in $names) {
    $path = if ($name -eq 'AgentHarness') { $runtime } else { Join-Path $Repositories $name }
    $sources[$name] = $path
    $entry = Get-HarnessRevision $path -Locked:$Locked
    if ($ExpectedRevisions.ContainsKey($name) -and $entry.commit -ne $ExpectedRevisions[$name]) {
        throw "$name revision does not match the expected commit."
    }
    $sdk = (Get-Content -Raw -LiteralPath (Join-Path $path 'global.json') | ConvertFrom-Json).sdk.version
    Push-Location -LiteralPath $path
    try {
        $entry.sdk = dotnet --version
        if ($LASTEXITCODE -or $entry.sdk -ne $sdk) { throw "$name requires SDK $sdk. Found $($entry.sdk)." }
    }
    finally { Pop-Location }
    $entry.version = (Get-Content -Raw -LiteralPath (Join-Path $path 'version.json') | ConvertFrom-Json).version
    $revisions[$name] = $entry
    if ($name -eq 'DotNetStyle') { continue }
    [xml]$props = Get-Content -LiteralPath (Join-Path $path 'Directory.Build.props') -Raw
    Assert-HarnessVersion "$name DotNetStyle" ($props.SelectSingleNode('//StyleVersion').InnerText) $revisions.DotNetStyle.version
    if ($name -ne 'AgentHarness') {
        Assert-HarnessVersion "$name runtime" ($props.SelectSingleNode('//HarnessVersion').InnerText) $revisions.AgentHarness.version
    }
}
$revisions | ConvertTo-Json | Write-Host
if ($PreflightOnly) { return }

$work = [IO.Directory]::CreateTempSubdirectory('HarnessVerification-')
$feed = $work.CreateSubdirectory('feed').FullName
$cache = $work.CreateSubdirectory('packages').FullName
$configPath = Join-Path $work.FullName 'NuGet.Config'
[xml]$config = Get-Content -LiteralPath (Join-Path $runtime 'NuGet.Config') -Raw
$config.configuration.packageSources.add.Where({ $_.key -eq 'github' })[0].value = $feed
$config.Save($configPath)

function Invoke-HarnessBuildStep([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Failed in $PWD running dotnet $Arguments" }
}

function Test-HarnessCheckout([string]$Name, [switch]$Pack) {
    Push-Location -LiteralPath $sources[$Name]
    try {
        $common = @('-c', 'Release', '-m:1', "-p:RestorePackagesPath=$cache", '-p:PublicRelease=true')
        Invoke-HarnessBuildStep (@('build', "-p:RestoreConfigFile=$configPath") + $common)
        if ($Name -ne 'DotNetStyle') { Test-HarnessAssemblies $sources[$Name] }
        Invoke-HarnessBuildStep (@('test', '--no-build') + $common)
        if ($Pack) {
            Invoke-HarnessBuildStep (@('pack', '--no-build', '-o', $feed) + $common)
            $id = if ($Name -eq 'AgentHarness') { 'AgentHarness.Composition' } else { $Name }
            $archive = Join-Path $feed "$id.$($revisions[$Name].version).nupkg"
            if (!(Test-Path -LiteralPath $archive -PathType Leaf)) { throw "Missing pinned package $archive" }
        }
        else {
            $project = if ($Name -eq 'AgentHarness.Desktop') { 'AgentHarness.Desktop' } else { 'AgentHarness.EvalCli' }
            $version = dotnet msbuild "src/$project/$project.csproj" -p:Configuration=Release -p:PublicRelease=true "-p:RestorePackagesPath=$cache" -target:GetBuildVersion -getProperty:NuGetPackageVersion
            if ($LASTEXITCODE -or !$version) { throw "Cannot determine package version for $Name." }
            $revisions[$Name].version = $version
        }
    }
    finally { Pop-Location }
}

function Test-HarnessRelease {
    $oldConfig = $env:RestoreConfigFile
    $oldCache = $env:NUGET_PACKAGES
    $oldPublic = $env:PublicRelease
    Push-Location -LiteralPath $sources['AgentHarness.Evaluation']
    try {
        $env:RestoreConfigFile = $configPath
        $env:NUGET_PACKAGES = $cache
        $env:PublicRelease = 'true'
        $tool = $work.CreateSubdirectory('eval').FullName
        Invoke-HarnessBuildStep @('pack','src/AgentHarness.EvalCli','-c','Release','--no-build','-o',$tool)
        Invoke-HarnessBuildStep @('run','-c','Release','--no-build','--project','src/AgentHarness.EvalCli','--','--help')
        python scripts/verify-tool.py $tool
        if ($LASTEXITCODE) { throw 'Evaluation tool package failed.' }
        python -m unittest discover -s benchmarks
        if ($LASTEXITCODE) { throw 'Benchmark tests failed.' }
        Set-Location -LiteralPath $sources['AgentHarness.Desktop']
        $desktop = $work.CreateSubdirectory('desktop').FullName
        & ./scripts/publish-desktop.ps1 -OutputDirectory $desktop
        $archive = @(Get-ChildItem -LiteralPath $desktop -Filter '*.zip')
        if ($archive.Count -ne 1) { throw 'Expected one Studio archive.' }
        & ./scripts/verify-desktop-package.ps1 -Archive $archive[0].FullName
    }
    finally {
        Pop-Location
        $env:RestoreConfigFile = $oldConfig
        $env:NUGET_PACKAGES = $oldCache
        $env:PublicRelease = $oldPublic
    }
}

Write-Host "Verification output in $($work.FullName)"
Push-Location -LiteralPath $runtime
try { & ./scripts/test-workspace-contract.ps1 -Repositories $Repositories }
finally { Pop-Location }
Test-HarnessCheckout 'DotNetStyle' -Pack
Test-HarnessCheckout 'AgentHarness' -Pack
& (Join-Path $PSScriptRoot 'test-packages.ps1') -FeedPath $feed -ConfigPath $configPath
Test-HarnessCheckout 'AgentHarness.Desktop'
Test-HarnessCheckout 'AgentHarness.Evaluation'
if ($ReleaseChecks) { Test-HarnessRelease }
foreach ($name in $names) {
    $final = Get-HarnessRevision $sources[$name] -Locked:$Locked
    if ($final.commit -ne $revisions[$name].commit) { throw "$name changed during verification." }
}
$archives = Get-ChildItem -LiteralPath $feed -Filter '*.nupkg' | ForEach-Object {
    [ordered]@{ name = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
}
$record = [ordered]@{ locked = [bool]$Locked; releaseChecks = [bool]$ReleaseChecks; revisions = $revisions; packages = $archives }
$record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $feed 'verified.json')
if ($CandidateDirectory) { Copy-Item -LiteralPath $feed -Destination $CandidateDirectory -Recurse }
Write-Host "Verified candidate metadata in $feed/verified.json"
