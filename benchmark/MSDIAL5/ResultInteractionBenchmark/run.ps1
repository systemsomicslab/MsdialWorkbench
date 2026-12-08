param(
    [Parameter(Mandatory=$true)][string]$AppBin,
    [Parameter(Mandatory=$true)][string]$AlignmentFile,
    [string]$DatasetFile,
    [ValidateSet('RefMatched','Ms2Acquired')][string]$Filter = 'RefMatched',
    [switch]$CheckSelectionRetention,
    [switch]$ProbeTable
)
$ErrorActionPreference = 'Stop'
if (($CheckSelectionRetention -or $ProbeTable) -and -not $DatasetFile) { throw 'The selected mode requires -DatasetFile.' }
if ($CheckSelectionRetention -and $ProbeTable) { throw 'Choose one diagnostic mode.' }
$appBinPath = (Resolve-Path -LiteralPath $AppBin).Path
$dataPath = (Resolve-Path -LiteralPath $AlignmentFile).Path
$bin = (New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'bin')).FullName
$out = (New-Item -ItemType Directory -Path (Join-Path $bin ([Guid]::NewGuid().ToString('N')))).FullName
try {
    Copy-Item -Path (Join-Path $appBinPath '*.dll') -Destination $out
    Copy-Item -LiteralPath (Join-Path $appBinPath 'MSDIAL.exe') -Destination $out
    Copy-Item -LiteralPath (Join-Path $appBinPath 'MSDIAL.exe.config') -Destination (Join-Path $out 'ResultInteractionBenchmark.exe.config')
    $framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
    $references = @('mscorlib.dll','System.dll','System.Core.dll','System.Xaml.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','System.Xml.dll','System.Xml.Linq.dll','Facades\netstandard.dll') | ForEach-Object { '/reference:"' + (Join-Path $framework $_) + '"' }
    # Vendor DLLs can be native and cannot be passed as compiler references.
    $references += Get-ChildItem $out -Filter '*.dll' | Where-Object { $_.Name -notin @('timsdata.dll','MassLynxRaw.dll') } | ForEach-Object { '/reference:"' + $_.FullName + '"' }
    $references += '/reference:"' + (Join-Path $out 'MSDIAL.exe') + '"'
    $response = Join-Path $out 'refs.rsp'
    $references | Set-Content -Encoding UTF8 -LiteralPath $response
    $sdk = (& dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.+)\]$', '$2\$1'
    $compiler = Join-Path $sdk 'Roslyn\bincore\csc.dll'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $exe = Join-Path $out 'ResultInteractionBenchmark.exe'
    & dotnet $compiler /nologo /nostdlib /langversion:latest /target:exe /platform:x64 /optimize+ "/out:$exe" "@$response" (Join-Path $PSScriptRoot 'Program.cs') (Join-Path $PSScriptRoot 'GuiBenchmark.cs')
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $LASTEXITCODE" }
    if ($DatasetFile) {
        $mode = if ($CheckSelectionRetention) { '--check-selection-retention' } elseif ($ProbeTable) { '--probe-table' } else { '--gui' }
        & $exe $mode $dataPath (Resolve-Path -LiteralPath $DatasetFile).Path $Filter
    } else {
        & $exe $dataPath
    }
    if ($LASTEXITCODE -ne 0) { throw "Benchmark failed: $LASTEXITCODE" }
} finally {
    $runPath = (Resolve-Path -LiteralPath $out).ProviderPath
    if ((Split-Path -Parent $runPath) -ne $bin) { throw "Unexpected benchmark staging path: $runPath" }
    Remove-Item -LiteralPath $runPath -Recurse -Force
}
