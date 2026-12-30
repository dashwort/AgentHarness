# Negative controls for the same policies used in the release build.
[CmdletBinding()]
param([string] $Repositories = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent))

$ErrorActionPreference = 'Stop'
$fixture = [IO.Directory]::CreateTempSubdirectory('HarnessRules-')
function Assert-HarnessFailure([scriptblock]$Action, [string]$Expected) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        return
    }
    throw "Expected failure containing $Expected"
}

function Test-HarnessEdge([string]$Project, [string]$Reference, [string]$Expected) {
    $file = Join-Path $fixture.FullName "$Project.csproj"
    "<Project><ItemGroup>$Reference</ItemGroup><Import Project=""Directory.Build.targets"" /></Project>" |
        Set-Content -LiteralPath $file
    $lines = dotnet msbuild $file -nologo -t:CheckHarnessReferences 2>&1
    if ($Expected) {
        if ($LASTEXITCODE -eq 0 -or ($lines -join ' ') -notlike "*$Expected*") {
            throw "$Project accepted a forbidden edge or failed unexpectedly. Expected $Expected. $lines"
        }
    }
    elseif ($LASTEXITCODE) { throw "$Project rejected a valid edge. $lines" }
}

$examples = @{
    'AgentHarness' = 'AgentHarness.Application'
    'AgentHarness.Desktop' = 'AgentHarness.Chat'
    'AgentHarness.Evaluation' = 'AgentHarness.Evaluation'
}
foreach ($repo in $examples.Keys) {
    Copy-Item -LiteralPath (Join-Path $Repositories "$repo/Directory.Build.targets") -Destination $fixture.FullName -Force
    if ($repo -eq 'AgentHarness.Desktop') {
        $boundary = 'tests/AgentHarness.Enforcement.Tests'
        $target = $fixture.CreateSubdirectory($boundary)
        Copy-Item -LiteralPath (Join-Path $Repositories "$repo/$boundary/StudioBoundary.targets") -Destination $target.FullName -Force
    }
    Test-HarnessEdge 'AgentHarness.Unclassified' '' 'AHB001'
    Test-HarnessEdge $examples[$repo] '<ProjectReference Include="AgentHarness.Domain.csproj" />' ''
    Test-HarnessEdge $examples[$repo] '<ProjectReference Include="AgentHarness.Cli.csproj" />' 'cannot reference'
    Test-HarnessEdge $examples[$repo] '<PackageReference Include="AgentHarness.Cli" />' 'cannot reference'
}

. (Join-Path $PSScriptRoot 'workspace-contract.ps1')
Assert-HarnessVersion 'sample' '1.2.3' '1.2.3'
Assert-HarnessFailure { Assert-HarnessVersion 'sample' '1.2.2' '1.2.3' } 'sample pins'
Assert-HarnessFailure { Assert-HarnessVersion 'sample' '' '1.2.3' } 'sample pins'
Assert-HarnessAssembly 'AgentHarness.Workspace' @('AgentHarness.Chat', 'AgentHarness.Domain')
Assert-HarnessFailure { Assert-HarnessAssembly 'AgentHarness.Workspace' @('AgentHarness.Adapters') } 'AHB002'
Assert-HarnessFailure { Assert-HarnessAssembly 'AgentHarness.Application' @('AgentHarness.Protocol') } 'AHB002'
Assert-HarnessFailure { Assert-HarnessAssembly 'AgentHarness.Domain' @('ThirdParty.Library') } 'AHB002'
Assert-HarnessFailure { Assert-HarnessAssembly 'AgentHarness.Other' @() } 'AHB001'

$compat = Join-Path $PSScriptRoot 'fixtures/0.2.5'
$legacy = @{}
foreach ($document in 'checkpoint','permissions','cli','studio','report','tape') {
    $legacy[$document] = Get-Content -Raw -LiteralPath (Join-Path $compat "$document.json") | ConvertFrom-Json
}
if ($legacy.checkpoint.format -ne 'agentharness-run' -or $legacy.studio.schemaVersion -ne 1 -or
    $legacy.report.taskVersion -ne '5' -or $legacy.tape.format -ne 2 -or
    $legacy.report.rows[0].id -ne $legacy.tape.task -or $legacy.report.rows[0].repeat -ne $legacy.tape.repeat -or
    ($legacy.permissions.mode -join ',') -ne 'ReadOnly,Project,FullAccess' -or
    $legacy.cli.id -ne $legacy.checkpoint.state.request.id -or $legacy.cli.outcome -ne $legacy.checkpoint.state.outcome) {
    throw 'Compatibility samples for 0.2.5 changed. Add new fixtures alongside them.'
}
foreach ($repo in 'AgentHarness','AgentHarness.Desktop','AgentHarness.Evaluation') {
    $workflow = Get-Content -Raw -LiteralPath (Join-Path $Repositories "$repo/.github/workflows/ci.yml")
    if ($workflow -notmatch '(?m)^  workspace:\s*$' -or $workflow -notmatch 'verify-workspace.ps1 -Locked' -or
        $workflow -notmatch '(?ms)^  verify:\s+needs: workspace\s') { throw "$repo CI must pass the coordinated check first." }
    if ($repo -ne 'AgentHarness.Desktop' -and $workflow -notmatch '(?ms)^  publish:.*?needs: \[verify, workspace\]') {
        throw "$repo must block publishing on a workspace failure."
    }
}
Write-Host 'Workspace contract tests passed.'
