[CmdletBinding()]
param([switch]$Signal, [switch]$MuteTest, [switch]$Aux)
$ErrorActionPreference = 'Stop'
foreach ($service in 'AudioEndpointBuilder','Audiosrv') {
    if ((Get-Service $service).Status -ne 'Running') { throw "$service is stopped" }
}
$manifest = Get-Content -LiteralPath "$PSScriptRoot/drivers.sha256"
$soundDevices = Get-CimInstance Win32_SoundDevice
foreach ($driver in 'SteamStreamingMicrophone','SteamStreamingSpeakers') {
    $devices = @($soundDevices | Where-Object { $_.PNPDeviceID -like "ROOT\$driver\*" })
    $devices | Format-Table PNPDeviceID,Status,ConfigManagerErrorCode | Out-Host
    if ($devices.Count -ne 1 -or $devices[0].ConfigManagerErrorCode -ne 0) {
        throw "Expected one healthy ROOT\$driver. Check Device Manager and pending reboots."
    }
    $binary = Join-Path $env:windir "System32/drivers/$driver.sys"
    $digest = (Get-FileHash -LiteralPath $binary).Hash
    if (!($manifest -like "$digest */$driver.sys")) {
        throw "Installed file differs from archived versions: $binary"
    }
    Write-Host "PASS $driver.sys $digest"
}

# Load the .NET Framework build in memory, without installing packages.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$archive = Join-Path $env:TEMP 'naudio.1.10.0.nupkg'
$hash = 'e4a80eed41dad794695f9c114432de4667d20bdfa80825aa94d159708cf29217'
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $hash) { throw "Invalid NAudio package at $archive" }
$directory = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid()))
try {
    $dll = Join-Path $directory.FullName 'NAudio.dll'
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net35/NAudio.dll'), $dll)
    } finally { $zip.Dispose() }
    [void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
    Add-Type -Path "$PSScriptRoot/Audio.cs" -ReferencedAssemblies $dll
    [SteamAudioCheck]::Run($Signal.IsPresent, $MuteTest.IsPresent, $Aux.IsPresent)
} finally {
    Remove-Item -LiteralPath $directory.FullName -Recurse -Force
}
