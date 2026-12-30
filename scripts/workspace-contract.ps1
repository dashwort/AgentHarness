# Loaded from verify-workspace.ps1 and from its negative controls.
function Assert-HarnessVersion([string]$Name, [string]$Actual, [string]$Expected) {
    if (!$Expected -or $Actual -cne $Expected) {
        throw "$Name pins '$Actual'. The candidate package version is '$Expected'."
    }
}

function Get-HarnessRevision([string]$Path, [switch]$Locked) {
    $sha = git -C $Path rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $sha -notmatch '^[0-9a-f]{40}$') { throw "Cannot identify revision at $Path" }
    $changes = git -C $Path status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0) { throw "Cannot check workspace at $Path" }
    if ($Locked -and $changes) { throw "Release verification requires a clean checkout at $Path" }
    return [ordered]@{ commit = $sha; dirty = [bool]$changes }
}

function Assert-HarnessAssembly([string]$Name, [string[]]$References) {
    # Additional direct use of transitive packages is explicit here, including
    # Domain in the Studio view models. A new assembly gets no implicit access.
    $edges = @{
        Domain = @()
        Ports = @('Domain')
        Application = @('Domain','Ports')
        Protocol = @('Domain','Ports')
        Adapters = @('Domain','Ports','Protocol')
        Composition = @('Domain','Ports','Application','Protocol','Adapters')
        Cli = @('Domain','Ports','Protocol','Composition')
        Chat = @('Domain')
        Workspace = @('Chat','Domain','Ports')
        StudioAdapters = @('Workspace','Chat','Adapters','Composition','Ports','Domain','Protocol')
        Desktop = @('Chat','Workspace','StudioAdapters','Domain')
        Evaluation = @('Domain','Ports','Composition','Protocol')
        EvalCli = @('Domain','Ports','Composition','Evaluation','Protocol')
    }
    $layer = $Name -replace '^AgentHarness\.', ''
    if (!$edges.ContainsKey($layer)) { throw "AHB001 Classify $Name in the assembly dependency tests." }
    foreach ($assembly in $References) {
        if ($assembly -like 'AgentHarness.*') {
            if ($edges[$layer] -contains ($assembly -replace '^AgentHarness\.', '')) { continue }
        }
        elseif ($layer -notin 'Domain','Ports','Application') { continue }
        elseif ($assembly -like 'System.*' -and $assembly -ne 'System.Text.Json') { continue }
        throw "AHB002 $Name depends on $assembly. Move the implementation behind a port."
    }
}

function Test-HarnessAssemblies([string]$Folder) {
    [xml]$solution = Get-Content -Raw -LiteralPath (Get-ChildItem -LiteralPath $Folder -Filter '*.slnx' -File).FullName
    $projects = @($solution.Solution.Project.Path)
    foreach ($source in 'src','evaluation') {
        $root = Join-Path $Folder $source
        if (!(Test-Path -LiteralPath $root)) { continue }
        foreach ($file in Get-ChildItem -Path $root -Recurse -File -Filter '*.csproj') {
            $relative = [IO.Path]::GetRelativePath($Folder, $file.FullName).Replace('\','/')
            if ($relative -match '/(bin|obj)/') { continue }
            if ($relative -notin $projects) { throw "AHB001 Include $relative in the verified solution." }
            $out = Join-Path $file.DirectoryName 'bin/Release'
            $binaries = @(Get-ChildItem -LiteralPath $out -Recurse -File -Filter "$($file.BaseName).dll" |
                Where-Object FullName -NotMatch '[/\\](publish|ref)[/\\]')
            if (!$binaries) { throw "No Release assembly found for $relative" }
            foreach ($binary in $binaries) {
                $reader = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($binary.FullName))
                try {
                    $meta = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
                    $name = $meta.GetString($meta.GetAssemblyDefinition().Name)
                    if ($name -ne $file.BaseName) { throw "Assembly identity mismatch for $relative" }
                    $refs = foreach ($reference in $meta.AssemblyReferences) {
                        $meta.GetString($meta.GetAssemblyReference($reference).Name)
                    }
                    Assert-HarnessAssembly $name $refs
                }
                finally { $reader.Dispose() }
            }
        }
    }
}
