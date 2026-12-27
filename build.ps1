[CmdletBinding()]
param(
    [string]$GameDirectory,
    [string]$Compiler,
    [switch]$Test,
    [switch]$Install,
    [switch]$Package
)
$ErrorActionPreference = 'Stop'
if (!$GameDirectory) { $GameDirectory = $env:CITY_DIRECTIONS_GAME }
if (!$GameDirectory) { $GameDirectory = Split-Path -Parent $PSScriptRoot }
$GameDirectory = (Resolve-Path -LiteralPath $GameDirectory).Path
$managed = Join-Path $GameDirectory 'Cities2_Data\Managed'
if (!(Test-Path -LiteralPath (Join-Path $managed 'Game.dll'))) { throw 'Pass -GameDirectory with the folder containing Cities2.exe.' }
if (!$Compiler) {
    $finder = Join-Path $GameDirectory 'Cities2_Data\Content\Game\.ModdingToolchain\vswhere.exe'
    if (Test-Path -LiteralPath $finder) {
        $Compiler = & $finder -latest -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    }
    if (!$Compiler) {
        $Compiler = Get-ChildItem -Path 'C:\Program Files*\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler)) { throw 'Install Visual Studio Build Tools with Roslyn or pass -Compiler with the path to csc.exe.' }
$bin = Join-Path $PSScriptRoot 'out'
$out = Join-Path $bin 'CityDirections'
[void](New-Item -ItemType Directory -Path $out -Force)
$references = @('mscorlib','netstandard','System','System.Core','System.Runtime','System.Runtime.Serialization',
    'Game','Colossal.Core','Colossal.Collections','Colossal.Mathematics','Colossal.Logging','Colossal.UI',
    'Colossal.UI.Binding','Colossal.IO.AssetDatabase','Colossal.Localization','Newtonsoft.Json','Unity.Collections',
    'Unity.Mathematics','Unity.Entities','Unity.Burst','UnityEngine','UnityEngine.CoreModule','Unity.InputSystem',
    'UnityEngine.SharedInternalsModule','Cinemachine','cohtml.Net')
$opts = @('/noconfig','/nostdlib+','/nologo','/utf8output','/langversion:9.0','/deterministic+','/optimize+','/target:library',
    "/out:$out\CityDirections.dll", "/pathmap:$PSScriptRoot=.")
foreach ($ref in $references) { $opts += "/reference:$managed\$ref.dll" }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name | Select-Object -ExpandProperty FullName)
& $Compiler @opts @sources
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
$files = @('CityDirections.dll','CityDirections.mjs','CityDirections.css')
& node.exe (Join-Path $PSScriptRoot 'ui\bundle.cjs') $out
if ($LASTEXITCODE -ne 0) { throw 'UI assembly failed.' }
& node.exe --check (Join-Path $out 'CityDirections.mjs')
if ($LASTEXITCODE -ne 0) { throw 'UI module failed syntax validation.' }
Write-Output "Built $out"
if ($Test) {
    $tests = Join-Path $PSScriptRoot 'tests'
    & $Compiler /nologo /langversion:9.0 /optimize+ /target:exe /nowarn:0649 "/out:$bin\DirectionsTests.exe" "$PSScriptRoot\src\RouteLogic.cs" "$PSScriptRoot\src\DriveTiming.cs" "$PSScriptRoot\src\RideTiming.cs" "$PSScriptRoot\src\TransitLogic.cs" "$PSScriptRoot\src\TrafficScale.cs" "$PSScriptRoot\src\IdealGraph.cs" "$tests\RouteLogicTests.cs" "$tests\DriveTimingTests.cs" "$tests\RideTimingTests.cs" "$tests\TransitLogicTests.cs" "$tests\TransferTests.cs" "$PSScriptRoot\src\ElevationGrid.cs" "$tests\ElevationTests.cs" "$PSScriptRoot\src\TransitPreferences.cs" "$tests\EditorTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    & "$bin\DirectionsTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Route tests failed.' }
    & $Compiler /nologo /langversion:9.0 /optimize+ /target:exe /nowarn:0649 "/out:$bin\ConnectionLogicTests.exe" "$PSScriptRoot\src\ConnectionLogic.cs" "$tests\ConnectionLogicTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Connection test compilation failed.' }
    & "$bin\ConnectionLogicTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Connection tests failed.' }
    # Offline service fixtures link the same managed component types and
    # movement helpers as the mod. No city, save files or Unity process.
    $fixture = @($opts | Where-Object { $_ -notlike '/target:*' -and $_ -notlike '/out:*' })
    $fixture += @('/target:exe','/nowarn:0649',"/out:$bin\ServiceClockTests.exe","$tests\ServiceClockTests.cs")
    foreach ($piece in @('ServiceData','ServiceFleet','ServiceRuns','ServiceSchedule','LiveApproach','TransitLive','TransitTimes','IdealTimes',
        'RideTiming','DriveTiming','TransitLogic','RouteLogic','RoadHistory','TrafficScale')) { $fixture += "$PSScriptRoot\src\$piece.cs" }
    & $Compiler @fixture
    if ($LASTEXITCODE -ne 0) { throw 'Service fixture compilation failed.' }
    & "$bin\ServiceClockTests.exe" $managed
    if ($LASTEXITCODE -ne 0) { throw 'Service clock tests failed.' }
    & $Compiler /nologo /langversion:9.0 /optimize+ /target:exe "/out:$bin\StationInspectionTests.exe" "$PSScriptRoot\src\StationInspection.cs" "$tests\StationInspectionTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Station fixture compilation failed.' }
    & "$bin\StationInspectionTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Station inspection tests failed.' }
    & node.exe "$tests\ui-tests.mjs"
    if ($LASTEXITCODE -ne 0) { throw 'UI tests failed.' }
    & node.exe "$tests\localization.mjs"
    if ($LASTEXITCODE -ne 0) { throw 'Localization tests failed.' }
    & node.exe "$tests\rail-focus.cjs"
    if ($LASTEXITCODE -ne 0) { throw 'Railway focus tests failed.' }
}
if ($Package) {
    $zip = Join-Path $bin 'CityDirections.zip'
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stream = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
    try {
        $archive = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($name in $files) {
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $out $name),"CityDirections/$name")
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    Write-Output "Packaged $zip"
}
if ($Install) {
    if (Get-Process -Name 'Cities2' -ErrorAction SilentlyContinue) { throw 'Close the running city before installing an updated DLL.' }
    $dest = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\CityDirections'
    [void](New-Item -ItemType Directory -Path $dest -Force)
    foreach ($name in $files) {
        $from = Join-Path $out $name
        $to = Join-Path $dest $name
        Copy-Item -LiteralPath $from -Destination $to -Force
        if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) { throw "File mismatch for $to" }
    }
    Write-Output "Installed and verified $dest"
}
