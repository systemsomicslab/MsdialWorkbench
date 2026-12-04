param(
    [Parameter(Mandatory=$true)][string]$ConsolePath,
    [Parameter(Mandatory=$true)][string]$TestAssembly,
    [Parameter(Mandatory=$true)][string]$WorkRoot,
    [int]$Repeats = 3
)
$ErrorActionPreference = 'Stop'
$root = Join-Path $WorkRoot ('target-mode-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
New-Item -ItemType Directory -Path $root -Force | Out-Null
$source = Join-Path $root 'fixture.mzML'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $TestAssembly).Path)
$writer = $assembly.GetType('MsdialCoreTestAppTests.Process.SyntheticLcmsMzml').GetMethod('Write')
$compounds = [Collections.Generic.List[ValueTuple[double,double,double]]]::new()
foreach ($v in @(@(150.1,0.3),@(200.1,0.5),@(300.2,0.7),@(400.3,0.9),@(500.4,1.1))) {
    $compounds.Add([ValueTuple[double,double,double]]::new($v[0],$v[1],100000))
}
$invokeArgs = [object[]]::new(4)
$invokeArgs[0] = $source.PSObject.BaseObject
$invokeArgs[1] = $compounds.PSObject.BaseObject
$invokeArgs[2] = [double]0.02
$invokeArgs[3] = [double]1.5
$writer.Invoke($null, $invokeArgs) | Out-Null
$results = @()
for ($r=1; $r -le $Repeats; $r++) {
    foreach ($target in @($false,$true)) {
        $name = if ($target) { "target-$r" } else { "untargeted-$r" }
        $folder = Join-Path $root $name
        $inputDir = New-Item -ItemType Directory -Path (Join-Path $folder 'raw') -Force
        $outputDir = New-Item -ItemType Directory -Path (Join-Path $folder 'output') -Force
        Copy-Item -LiteralPath $source -Destination (Join-Path $inputDir.FullName 'sample.mzML')
        $method = Join-Path $folder 'method.txt'
        $lines = @('Together with alignment: False','Number of threads: 1','Retention time end: 1.5',
            'MS1 mass range begin: 100','MS1 mass range end: 600','Mass slice width: 0.1',
            'Minimum peak height: 1000','Target omics: Metabolomics','Ion mode: Positive')
        [IO.File]::WriteAllLines($method,$lines)
        $commitGiB = Get-CimInstance Win32_OperatingSystem | ForEach-Object { ($_.TotalVirtualMemorySize-$_.FreeVirtualMemory)/1MB }
        if ($commitGiB -ge 190) { throw "Committed memory $commitGiB GiB; refusing to start Console" }
        $arguments = @('lcms','-i',$inputDir.FullName,'-o',$outputDir.FullName,'-m',$method)
        if ($target) { $arguments += @('-t','200.1') }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        & $ConsolePath @arguments *> (Join-Path $folder 'console.log')
        $exitCode = $LASTEXITCODE
        $watch.Stop()
        if ($exitCode -ne 0) { throw "Console failed: $name, exit $exitCode" }
        $peakFile = Get-ChildItem -LiteralPath $outputDir.FullName -Filter '*.mdpeak' | Select-Object -First 1
        $peaks = @(Import-Csv -LiteralPath $peakFile.FullName -Delimiter "`t")
        $massColumn = @('Precursor m/z','m/z','Mass') | Where-Object { $_ -in $peaks[0].PSObject.Properties.Name } | Select-Object -First 1
        if (-not $massColumn) { throw 'Cannot find the exported m/z column' }
        $masses = @($peaks | ForEach-Object { [double]::Parse($_.$massColumn,[Globalization.CultureInfo]::InvariantCulture) })
        $range = $masses | Measure-Object -Minimum -Maximum
        $results += [pscustomobject]@{Mode=$name;Seconds=$watch.Elapsed.TotalSeconds;Peaks=$peaks.Count;
            MinMz=$range.Minimum;MaxMz=$range.Maximum;Masses=$masses;CommitGiB=$commitGiB}
    }
}
$results | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $root 'results.json') -Encoding utf8
$results | Format-Table Mode,Seconds,Peaks,MinMz,MaxMz
Write-Output "Benchmark output: $root"
