$ErrorActionPreference = 'Stop'
$sample = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$feed = (Resolve-Path artifacts).Path
$version = (Get-Item artifacts/AgentHarness.Core.*.nupkg).BaseName.Substring('AgentHarness.Core.'.Length)
dotnet new console -o $sample --name Consumer --no-restore
if ($LASTEXITCODE) { throw 'Sample creation failed' }
Push-Location $sample
try {
    foreach ($package in 'AgentHarness.Core','AgentHarness.Adapters') {
        dotnet add package $package --version $version --no-restore
        if ($LASTEXITCODE) { throw "Failed to reference $package" }
    }
    'Console.WriteLine(typeof(AgentHarness.Adapters.Models.HttpModel).Assembly.FullName);' | Set-Content Program.cs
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
