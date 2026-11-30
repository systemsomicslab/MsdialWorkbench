# Checks the C# files added since -Base against the code style in .editorconfig.
# Existing files are left alone, so a pull request is never asked to restyle code it did not write.
# The projects must be restored first. Exits non-zero when an added file breaks a rule.
param(
    [string]$Base = 'HEAD^1'
)

$ErrorActionPreference = 'Stop'
# Resolve-Path turns git's forward slashes into the platform's separators that Split-Path returns.
$root = (Resolve-Path (git rev-parse --show-toplevel).Trim()).Path
Set-Location $root

# The style rules to check. Roslyn applies each only where the project's LangVersion supports it
# (file-scoped namespaces need C# 10), so projects pinned to an older version pass.
$diagnostics = @('IDE0161')

# Three dots: against the merge base, so files that only the base branch added or removed are not counted.
$added = @(git diff --name-only --diff-filter=A "$Base...HEAD" -- '*.cs')
if ($LASTEXITCODE -ne 0) { throw "git diff against $Base failed" }
if ($added.Count -eq 0) {
    Write-Host 'No C# files added.'
    exit 0
}

# Group the added files by the project that owns them: the nearest folder upward with a .csproj.
$byProject = @{}
foreach ($file in $added) {
    $dir = Split-Path -Parent (Join-Path $root $file)
    $project = $null
    while ($dir -and $dir.StartsWith($root)) {
        $project = Get-ChildItem -Path $dir -Filter *.csproj -File | Select-Object -First 1
        if ($project) { break }
        $dir = Split-Path -Parent $dir
    }
    if (-not $project) {
        Write-Host "Skipped (no project): $file"
        continue
    }
    if (-not $byProject.ContainsKey($project.FullName)) { $byProject[$project.FullName] = @() }
    $byProject[$project.FullName] += $file
}

$fixes = @()
foreach ($project in $byProject.Keys) {
    $files = $byProject[$project]
    Write-Host "== $project"
    dotnet format style $project --no-restore --verify-no-changes --severity info --diagnostics $diagnostics --include $files
    if ($LASTEXITCODE -ne 0) {
        $fixes += "dotnet format style `"$project`" --no-restore --severity info --diagnostics $($diagnostics -join ' ') --include $($files -join ' ')"
    }
}

if ($fixes.Count -gt 0) {
    Write-Host ''
    Write-Host 'An added file does not follow .editorconfig. To fix it, run:'
    $fixes | ForEach-Object { Write-Host "  $_" }
    exit 1
}
