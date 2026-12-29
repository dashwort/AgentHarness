param([string]$FeedPath = "artifacts")
$ErrorActionPreference = 'Stop'
$example = Join-Path $PSScriptRoot '../examples/Program.cs'
$sample = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$feed = (Resolve-Path -LiteralPath $FeedPath).Path
$packages = @(Get-ChildItem -LiteralPath $feed -Filter 'AgentHarness.Composition.*.nupkg')
if ($packages.Count -ne 1) { throw 'Expected one composition package in the feed' }
$version = $packages[0].BaseName.Substring('AgentHarness.Composition.'.Length)
dotnet new console -o $sample --name Consumer --no-restore
if ($LASTEXITCODE) { throw 'Sample creation failed' }
Push-Location $sample
try {
    foreach ($package in 'AgentHarness.Composition','AgentHarness.Ports','AgentHarness.Domain') {
        dotnet add package $package --version $version --no-restore
        if ($LASTEXITCODE) { throw "Failed to reference $package" }
    }
    Copy-Item -LiteralPath $example -Destination Program.cs -Force
    dotnet restore "-p:RestoreAdditionalProjectSources=$feed" --packages ./obj/packages
    if ($LASTEXITCODE) { throw 'Package restore failed' }
    dotnet run --no-restore
    if ($LASTEXITCODE) { throw 'Package consumer failed' }
    if (Select-String 'DotNetStyle|Nerdbank.GitVersioning|AgentHarness.Architecture' obj/project.assets.json) {
        throw 'A development dependency escaped into the consumer'
    }
} finally {
    Pop-Location
}
