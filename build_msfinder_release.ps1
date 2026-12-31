#! /usr/bin/env pwsh

# Builds the MS-FINDER release archive: the GUI (MSFINDER.exe) and the console (MsfinderConsoleApp.exe) from
# one commit, in one folder, with the databases both of them read:
#   <PackageName>.zip
#
#   ./build_msfinder_release.ps1 -LibraryPath <folder> -RawDataHandlerFeed <folder> -ForbiddenStringsFile <file>
#
# The console project is not referenced by the GUI project, so building the GUI does not build it. The archives
# of v3.72 to v3.74 were made from the GUI output alone and had no console. This script builds both, and it
# fails, naming everything that is wrong, when the package lacks the console, a database or the README, when a
# database is not the file with the checksum below, when there is a file that does not belong in a package, when
# RawDataHandler.dll is not the one of the given feed, or when a file holds a readable vendor license key.
# The same checks run on any unpacked package, except the one against the feed, with
#   ./build_msfinder_release.ps1 -VerifyPackage <folder> -ForbiddenStringsFile <file>
#
# Five databases and the list of their sources are not in git. LibraryPath is a folder that has them; they are
# recognized by checksum. Those named in $unpublished below are not published yet. The others are at
# https://zenodo.org/records/12618137 .
#
# "Release" takes RawDataHandler, which carries the vendors' readers, from a private feed.
# Restore uses only nuget.org and that feed, whatever else the user's own NuGet.Config lists. The file
# ForbiddenStringsFile has one private string per line (the license keys) and stays outside the repository;
# only its line numbers are ever printed. "Release vendor unsupported" needs neither: it takes
# RawDataHandler-Vendor-UnSupported from ./Assemblies.

[CmdletBinding(DefaultParameterSetName = 'Build')]
Param(
    [Parameter(ParameterSetName = 'Build', Mandatory = $true)]
    [string]$LibraryPath,
    [Parameter(ParameterSetName = 'Build')]
    [string]$OutputPath = './artifacts/msfinder',
    [Parameter(ParameterSetName = 'Build')]
    [ValidateSet('Release', 'Release vendor unsupported')]
    [string]$Configuration = 'Release',
    [Parameter(ParameterSetName = 'Build')]
    [string]$RawDataHandlerFeed = '',
    # The checkout to build, to package another commit than this script's. Default: the script's own.
    [Parameter(ParameterSetName = 'Build')]
    [string]$RepositoryPath = '',
    # Name of the archive and of the folder in it. Default: MSFINDER-<commit>-net472
    [Parameter(ParameterSetName = 'Build')]
    [string]$PackageName = '',
    [Parameter(ParameterSetName = 'Build')]
    [string]$ReadmePath = '',
    [Parameter(ParameterSetName = 'Build')]
    [int]$MaxCpuCount = [Math]::Min(16, [Environment]::ProcessorCount),

    [Parameter(ParameterSetName = 'Verify', Mandatory = $true)]
    [string]$VerifyPackage,

    [string]$ForbiddenStringsFile = ''
)

$ErrorActionPreference = 'Stop'

$framework = 'net472'
$releaseFiles = Join-Path $PSScriptRoot 'src/MSFINDER/Distribution'

$requiredFiles = @(
    'MSFINDER.exe', 'MSFINDER.exe.config',
    'MsfinderConsoleApp.exe', 'MsfinderConsoleApp.exe.config', 'MsfinderConsoleApp-Param.txt', 'Example/Tryptophan.mat',
    'MsfinderCommon.dll', 'StructureFinder.dll', 'MolecularFormulaFinder.dll', 'Common.dll',
    'CytoscapeLocal/MsfinderCytoscapeViewer.html',
    'README.txt', 'LGPL.txt', 'THIRD-PARTY-LICENSE-README.md', 'BUILD-INFO.txt', 'SHA256SUMS.txt', 'LipidQueries.INI'
)

# Resources a package has, and nothing else: an extra file there could be somebody's private library.
# A checksum is given for the databases that are not in the repository.
$resources = [ordered]@{
    'AdductNegatives.anf'                = ''
    'AdductPositives.apf'                = ''
    'Biotransformation-VS1.fbt'          = ''
    'ChemOntologyDB_vs2.cho'             = ''
    'EIMS-DBs-vs1.egm'                   = ''
    'EiFragmentDB_vs1.eif'               = ''
    'LipidQueryMaster.txt'               = ''
    'MsfinderFormulaDB-VS13.efd'         = '' # not the default; for settings that name it
    'NeutralLossDB_vs2.ndb'              = ''
    'ProductIonLib_vs1.pid'              = ''
    'UniqueFragmentLib_vs1.ufd'          = ''
    'InchikeyClassyfireDB-VS6.icd'       = 'a4e5e874ca89c8968d2ab5eb52f640709edc5054937c666ff8e8e2d595304c7c'
    'MINEs-StructureDB-vs1.msd'          = 'a204280326e7e5ca8b94d123bf7b35e028d0e54fc2ca97ef054513ecaf41b940'
    'MsfinderFormulaDB-VS14.efd'         = '212517c3972e14db35de321d5a8203947a98481f1c15beb8bba39ec79e34bb1b'
    'MsfinderStructureDB-VS16.esd'       = 'bf622fbf7702c843f369bece5d68cf71d1e9864b52013dacfc5deda5bfa1b634'
    'MSMS-DBs-vs1.etm'                   = '49890ea124fe681f7f4751d23425f7fd1ff68887c4c463d3620248cce7dbca44'
    'sources.md'                         = '4164f7f67428c4262a13cd53547accdd768252d0a2ab5b20e29c9ee2493b43d2'
}
# Not published yet: a package with them is not to be passed on, and its BUILD-INFO.txt says so. When they are,
# empty this list and give the new address here and in MsfinderCommonStandard.csproj.
$unpublished = @('InchikeyClassyfireDB-VS6.icd', 'MsfinderFormulaDB-VS14.efd', 'MsfinderStructureDB-VS16.esd', 'sources.md')
# Written by the first run of either program into Resources. They are shipped so that the first run does not
# have to write there: two consoles started together on a fresh folder would both try to.
$caches = @('MsfinderFormulaDB-VS14_bin.efd', 'MsfinderStructureDB-VS16_bin.esd', 'MINEs-StructureDB-vs1_bin.msd')

# What else may be in a package, outside Resources. Any other file is refused: somebody's spectral or structure
# library, debugging symbols, a developer's settings or NuGet configuration, version control data.
$otherFiles = @(
    '[^/]+\.dll(\.config)?', 'NCDK\.Display\.xml', 'x64/[^/]+\.dll',
    'lib/.+\.dll', 'lib/Shimadzu/(readme\.txt|setting\.xml|Newtonsoft\.Json\.xml|System\.ValueTuple\.xml)',
    'CytoscapeLocal/(elements|style)\.json', 'CytoscapeLocal/assembly/.+\.(js|css|map|png)'
)

# What the vendors' keys look like, for a key the private file does not know: a long run of hex digits ended by
# '|', and a <license_key> element; each as single-byte and as UTF-16 text.
$keyPatterns = @(
    '[0-9A-Fa-f]{64,}\|', '(?:[0-9A-Fa-f]\x00){64,}\|\x00',
    '<license_key', '<\x00l\x00i\x00c\x00e\x00n\x00s\x00e\x00_\x00k\x00e\x00y'
)

$latin1 = [Text.Encoding]::GetEncoding(28591)

# Not Get-FileHash: Windows PowerShell does not find it when it is started from PowerShell 7, whose module path it
# inherits.
function Get-StreamSha256([IO.Stream]$Stream) {
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha256.ComputeHash($Stream)).Replace('-', '').ToLowerInvariant() }
    finally { $sha256.Dispose(); $Stream.Dispose() }
}

function Get-Sha256([string]$Path) { Get-StreamSha256 ([IO.File]::OpenRead($Path)) }

function Get-RelativeFiles([string]$Folder) {
    $root = (Resolve-Path -LiteralPath $Folder).ProviderPath.TrimEnd('\', '/')
    Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') }
}

# The needles of one private string: the whole of it and its 40-character pieces, so that a key split over
# several constants is found too.
function Get-Needles([string]$Path) {
    $number = 0
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        $number++
        $text = $line.Trim()
        if ($text.Length -eq 0) { continue }
        if ($text.Length -lt 16) { throw "Line $number of the forbidden strings file is shorter than 16 characters." }
        $parts = @($text)
        for ($i = 0; $text.Length -gt 40 -and $i + 40 -le $text.Length; $i += 40) { $parts += $text.Substring($i, 40) }
        foreach ($part in $parts) {
            [pscustomobject]@{ Line = $number; Text = $latin1.GetString([Text.Encoding]::UTF8.GetBytes($part)) }
            [pscustomobject]@{ Line = $number; Text = $latin1.GetString([Text.Encoding]::Unicode.GetBytes($part)) }
        }
    }
}

# Every problem of an unpacked package, as text; nothing when it is complete.
function Get-PackageProblems([string]$Folder, [string]$ForbiddenStrings) {
    $files = @(Get-RelativeFiles $Folder)

    $needed = $requiredFiles + @($resources.Keys + $caches | ForEach-Object { "Resources/$_" })
    foreach ($name in $needed) {
        if ($files -notcontains $name) { "missing: $name" }
        elseif ((Get-Item -LiteralPath (Join-Path $Folder $name)).Length -eq 0) { "empty: $name" }
    }
    $hasVendorReaders = $files -contains 'RawDataHandler.dll'
    if (-not $hasVendorReaders -and $files -notcontains 'RawDataHandler-Vendor-UnSupported.dll') { 'missing: RawDataHandler.dll' }
    foreach ($name in $resources.Keys) {
        if ($resources[$name] -and $files -contains "Resources/$name" -and
            (Get-Sha256 (Join-Path $Folder "Resources/$name")) -ne $resources[$name]) {
            "not the expected file (checksum): Resources/$name"
        }
    }
    $allowed = "^($($otherFiles -join '|'))$"
    foreach ($name in $files) {
        if ($needed -notcontains $name -and $name -notmatch $allowed) { "not a file of the package: $name" }
    }

    if ($files -contains 'SHA256SUMS.txt') {
        $listed = @{}
        foreach ($line in [IO.File]::ReadAllLines((Join-Path $Folder 'SHA256SUMS.txt'))) {
            if ($line -match '^([0-9a-f]{64}) \*(.+)$') { $listed[$Matches[2]] = $Matches[1] }
        }
        foreach ($name in $files) {
            if ($name -eq 'SHA256SUMS.txt') { continue }
            if (-not $listed.ContainsKey($name)) { "not in SHA256SUMS.txt: $name" }
            elseif ($listed[$name] -ne (Get-Sha256 (Join-Path $Folder $name))) { "differs from SHA256SUMS.txt: $name" }
        }
    }

    $needles = @()
    if ($ForbiddenStrings) { $needles = @(Get-Needles $ForbiddenStrings) }
    if ($hasVendorReaders -and $needles.Count -eq 0) {
        'license keys not checked: a package with the vendor readers needs -ForbiddenStringsFile'
    }
    foreach ($name in $files) {
        $content = $latin1.GetString([IO.File]::ReadAllBytes((Join-Path $Folder $name)))
        $lines = @($needles | Where-Object { $content.IndexOf($_.Text, [StringComparison]::Ordinal) -ge 0 } | ForEach-Object { $_.Line } | Sort-Object -Unique)
        if ($lines.Count -gt 0) { "readable forbidden string (line $($lines -join ', ') of the private file): $name" }
        elseif (@($keyPatterns | Where-Object { [regex]::IsMatch($content, $_, 'IgnoreCase, CultureInvariant') }).Count -gt 0) { "text that looks like a license key: $name" }
    }
}

function Assert-Package([string]$Folder, [string]$ForbiddenStrings) {
    $problems = @(Get-PackageProblems $Folder $ForbiddenStrings)
    if ($problems.Count -gt 0) {
        Write-Host 'The package is not fit for release:'
        $problems | ForEach-Object { Write-Host "  $_" }
        throw "$($problems.Count) problem(s) in $Folder, listed above."
    }
}

if ($ForbiddenStringsFile) { $ForbiddenStringsFile = (Resolve-Path -LiteralPath $ForbiddenStringsFile).ProviderPath }

if ($PSCmdlet.ParameterSetName -eq 'Verify') {
    Assert-Package (Resolve-Path -LiteralPath $VerifyPackage).ProviderPath $ForbiddenStringsFile
    Write-Host "The package is complete: $VerifyPackage"
    return
}

$withVendorReaders = $Configuration -eq 'Release'
if ($withVendorReaders -and -not $RawDataHandlerFeed) { throw "-RawDataHandlerFeed is needed for the 'Release' configuration." }
if ($withVendorReaders -and -not $ForbiddenStringsFile) { throw "-ForbiddenStringsFile is needed for the 'Release' configuration: without it the license key check cannot run." }

if (-not $RepositoryPath) { $RepositoryPath = $PSScriptRoot }
$RepositoryPath = (Resolve-Path -LiteralPath $RepositoryPath).ProviderPath
$LibraryPath = (Resolve-Path -LiteralPath $LibraryPath).ProviderPath
$feed = if ($withVendorReaders) { (Resolve-Path -LiteralPath $RawDataHandlerFeed).ProviderPath } else { Join-Path $RepositoryPath 'Assemblies' }
$handlerId = if ($withVendorReaders) { 'RawDataHandler' } else { 'RawDataHandler-Vendor-UnSupported' }

# The archive names the commit it was built from, so there must be one.
$commit = git -C $RepositoryPath rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw "$RepositoryPath is not a git checkout." }
$changes = @(git -C $RepositoryPath status --porcelain)
if ($changes.Count -gt 0) { throw "$RepositoryPath has uncommitted changes, so no commit describes the build:`n$($changes -join "`n")" }
$shortCommit = git -C $RepositoryPath rev-parse --short=9 HEAD
if (-not $PackageName) { $PackageName = "MSFINDER-$shortCommit-$framework" }

New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
$OutputPath = (Resolve-Path -LiteralPath $OutputPath).ProviderPath
$work = Join-Path $OutputPath "work-$PackageName"
if (Test-Path -LiteralPath $work) { throw "$work is left from an earlier run. Remove it first." }
$stage = Join-Path $work $PackageName
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$nugetConfig = Join-Path $work 'nuget.config'
Set-Content -LiteralPath $nugetConfig -Encoding utf8 -Value @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
    <add key="RawDataHandler" value="$([Security.SecurityElement]::Escape($feed))" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
    <packageSource key="RawDataHandler">
      <package pattern="RawDataHandler" />
      <package pattern="RawDataHandler-*" />
      <package pattern="MassLynxSDK.x64" />
      <package pattern="Waters.MassLynxSDK" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@

# Both programs are built into folders of their own that did not exist before, so nothing left in a bin folder
# gets into the package, and are then put together. A file both have must be the same file.
$projects = [ordered]@{
    'MSFINDER.exe'           = 'src/MSFINDER/MSFINDER/MSFINDER.csproj'
    'MsfinderConsoleApp.exe' = 'src/MSFINDER/MsfinderConsoleAppCore/MsfinderConsoleAppCore.csproj'
}
foreach ($program in $projects.Keys) {
    $project = Join-Path $RepositoryPath $projects[$program]
    $built = Join-Path $work ([IO.Path]::GetFileNameWithoutExtension($program))
    # No lock files: the unsupported configuration would use them, and write new ones into the checkout.
    dotnet restore $project --configfile $nugetConfig "-p:Configuration=$Configuration" `
        -p:RestorePackagesWithLockFile=false -p:RestoreLockedMode=false "-p:NuGetLockFilePath=$work/no-lock-file.json"
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for $program" }
    # --no-incremental: an assembly an earlier build with other settings left in obj would be taken as it is.
    $options = @('--configuration', $Configuration, '--framework', $framework, "-maxcpucount:$MaxCpuCount", '-p:DebugType=none', '-p:DebugSymbols=false')
    dotnet build $project --no-restore --no-incremental @options
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $program" }
    dotnet publish $project --no-build --output $built -p:ErrorOnDuplicatePublishOutputFiles=false @options
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $program" }
    if (-not (Test-Path -LiteralPath (Join-Path $built $program))) { throw "The build of $($projects[$program]) has no $program." }

    foreach ($name in Get-RelativeFiles $built) {
        # The Shimadzu folders of RawDataHandler come with the .svn folders of their checkout.
        if ($name -like '*.pdb' -or $name -like '*/.svn/*') { continue }
        $source = Join-Path $built $name
        $target = Join-Path $stage $name
        if (Test-Path -LiteralPath $target) {
            if ((Get-Sha256 $source) -ne (Get-Sha256 $target)) { throw "MSFINDER.exe and MsfinderConsoleApp.exe need different versions of $name." }
            continue
        }
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath $source -Destination $target
    }
}

# The console's assembly carries the commit SourceLink saw.
$consoleVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $stage 'MsfinderConsoleApp.exe')).ProductVersion
if ($consoleVersion -notlike "*$commit*") { throw "MsfinderConsoleApp.exe was not built from $commit but says $consoleVersion." }

foreach ($name in $resources.Keys) {
    if (-not $resources[$name]) { continue }
    $source = Join-Path $LibraryPath $name
    if (-not (Test-Path -LiteralPath $source)) {
        $where = if ($unpublished -contains $name) { 'It is not published yet.' } else { 'It is published at https://zenodo.org/records/12618137 .' }
        throw "$name is not in $LibraryPath. $where"
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $stage "Resources/$name") -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'Example') | Out-Null
Copy-Item -LiteralPath (Join-Path $releaseFiles 'Tryptophan.mat') -Destination (Join-Path $stage 'Example')
Copy-Item -LiteralPath (Join-Path $releaseFiles 'MsfinderConsoleApp-Param.txt') -Destination $stage
if (-not $ReadmePath) { $ReadmePath = Join-Path $releaseFiles 'README.txt' }
Copy-Item -LiteralPath $ReadmePath -Destination (Join-Path $stage 'README.txt')
# The page of the molecular network view: the GUI's build copies it, but its publish leaves it out.
Copy-Item -LiteralPath (Join-Path $RepositoryPath 'src/MSFINDER/MSFINDER/CytoscapeLocal') -Destination $stage -Recurse
Copy-Item -LiteralPath (Join-Path $RepositoryPath 'LGPL.txt'), (Join-Path $RepositoryPath 'THIRD-PARTY-LICENSE-README.md') -Destination $stage

# The raw data library must be the feed's: a package of the same name and version from elsewhere would have come
# out of NuGet's cache unnoticed.
$assets = Get-Content -Raw -LiteralPath (Join-Path $RepositoryPath 'src/MSFINDER/MsfinderConsoleAppCore/obj/project.assets.json') | ConvertFrom-Json
$handler = $assets.libraries.PSObject.Properties.Name | Where-Object { $_ -like "$handlerId/*" } | Select-Object -First 1
if (-not $handler) { throw "The console was restored without $handlerId." }
$handlerVersion = $handler.Split('/')[1]
$handlerPackage = Join-Path $feed "$handlerId.$handlerVersion.nupkg"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($handlerPackage)
try {
    $feedHashes = @($archive.Entries | Where-Object { $_.FullName -like "lib/*/$handlerId.dll" } | ForEach-Object { Get-StreamSha256 $_.Open() })
}
finally { $archive.Dispose() }
$handlerHash = Get-Sha256 (Join-Path $stage "$handlerId.dll")
if ($feedHashes -notcontains $handlerHash) { throw "$handlerId.dll is not the one in $handlerPackage." }

# Run the packaged console once on the example. It must finish, and it writes the caches and LipidQueries.INI
# the package ships. MINEs is switched on for this, so that the console reads it and writes its cache too.
$trial = Join-Path $work 'trial run'
Copy-Item -LiteralPath (Join-Path $stage 'Example') -Destination $trial -Recurse
$trialMethod = Join-Path $work 'trial method.txt'
$settings = [IO.File]::ReadAllText((Join-Path $stage 'MsfinderConsoleApp-Param.txt'))
$settings = $settings.Replace('MinesNeverUse=True', 'MinesNeverUse=False').Replace('MinesOnlyUseForNecessary=False', 'MinesOnlyUseForNecessary=True')
[IO.File]::WriteAllText($trialMethod, $settings)
& (Join-Path $stage 'MsfinderConsoleApp.exe') predict -i $trial -m $trialMethod -o (Join-Path $trial 'result')
if ($LASTEXITCODE -ne 1) { throw "MsfinderConsoleApp.exe ended with $LASTEXITCODE on the example; 1 means finished." }
$structures = @(Get-ChildItem -LiteralPath (Join-Path $trial 'result') -Filter 'Structure result-*.txt')
if ($structures.Count -ne 1 -or @([IO.File]::ReadAllLines($structures[0].FullName)).Count -lt 2) { throw 'MsfinderConsoleApp.exe found no structure for the example.' }

$guiVersion = (([xml](Get-Content -Raw -LiteralPath (Join-Path $RepositoryPath 'src/MSFINDER/MSFINDER/Properties/Resources.resx'))).root.data |
    Where-Object { $_.name -eq 'VERSION' }).value
$info = @(
    "Package:        $PackageName"
    "Version shown:  $guiVersion"
    "Source:         https://github.com/systemsomicslab/MsdialWorkbench commit $commit"
    "Built:          $(Get-Date -Format 'yyyy-MM-dd'), configuration $Configuration, $framework"
    "Programs:       MSFINDER.exe (GUI), MsfinderConsoleApp.exe (console)"
    "$handlerId $handlerVersion, SHA-256 $handlerHash"
    'Databases not in the repository (https://zenodo.org/records/12618137 unless noted), SHA-256:'
)
$info += $resources.Keys | Where-Object { $resources[$_] } | ForEach-Object {
    "  $($resources[$_])  $_$(if ($unpublished -contains $_) { ' (not published yet)' })"
}
if ($unpublished) { $info += 'This package has databases that are not published yet. Do not pass it on.' }
[IO.File]::WriteAllLines((Join-Path $stage 'BUILD-INFO.txt'), [string[]]$info)

$sums = Get-RelativeFiles $stage | Where-Object { $_ -ne 'SHA256SUMS.txt' } | Sort-Object | ForEach-Object { "$(Get-Sha256 (Join-Path $stage $_)) *$_" }
[IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS.txt'), [string[]]$sums)

Assert-Package $stage $ForbiddenStringsFile

$zip = Join-Path $OutputPath "$PackageName.zip"
if (Test-Path -LiteralPath $zip) { throw "$zip exists already." }
# Entry by entry: in Windows PowerShell, Compress-Archive writes the paths with backslashes.
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in Get-RelativeFiles $stage | Sort-Object) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $stage $name), "$PackageName/$name", [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $archive.Dispose() }
Write-Host "Created $zip"
Write-Host "Size    $((Get-Item -LiteralPath $zip).Length) bytes"
Write-Host "SHA-256 $(Get-Sha256 $zip)"
