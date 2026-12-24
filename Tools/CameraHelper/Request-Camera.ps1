#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Script control of the camera helper. README.md explains the values.
#   Request-Camera.ps1                       Shows the current view, as -Get does
#   Request-Camera.ps1 -Right 5 -Orbit 90 -Tilt 10 -Zoom 0.5          Changes the view; combine any of the values
#   Request-Camera.ps1 -Center 900,430 -PictureSize 1280,720          Brings that point of the current picture to the middle
#   Request-Camera.ps1 -Set -X <x> -Y <y> -Z <z> -Yaw <deg> -Pitch <deg> -Distance <m>
#   Request-Camera.ps1 -View 'camera x=4106.889 y=529 z=5269.223 yaw=70 pitch=20 distance=40'   (a "Copy view" line)
#   Request-Camera.ps1 -Preset <name>        Request-Camera.ps1 -SavePreset <name>
#   Request-Camera.ps1 -Record <file.csv> [-Seconds 90] [-CountdownSeconds 5]   Records the camera work of a player
# -Picture <file.jpg> also saves a picture of the game window. Every call prints the resulting view as one line and
# returns the path of the result file.
# The request folder comes from -RequestDirectory; else from the current GameTest run (-RunsRoot, $GameTestDataRoot or
# GAMETEST_DATAROOT); else from the one running game that has the camera helper in its test home.
[CmdletBinding(DefaultParameterSetName = 'Change')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Get')][switch]$Get,
    [Parameter(Mandatory, ParameterSetName = 'Set')][switch]$Set,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$X,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$Y,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$Z,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$Yaw,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$Pitch,
    [Parameter(Mandatory, ParameterSetName = 'Set')][Parameter(ParameterSetName = 'Change')][double]$Distance,
    [Parameter(Mandatory, ParameterSetName = 'View')][string]$View,
    [Parameter(Mandatory, ParameterSetName = 'SavePreset')][string]$SavePreset,
    [Parameter(Mandatory, ParameterSetName = 'Record')][string]$Record,
    [Parameter(ParameterSetName = 'Record')][ValidateRange(1, 120)][double]$Seconds = 90,
    [Parameter(ParameterSetName = 'Record')][ValidateRange(0, 30)][double]$CountdownSeconds = 5,
    [Parameter(ParameterSetName = 'Change')][string]$Preset,
    [Parameter(ParameterSetName = 'Change')][ValidateCount(2, 2)][double[]]$Center,
    [Parameter(ParameterSetName = 'Change')][ValidateCount(2, 2)][ValidateRange(1, 100000)][double[]]$PictureSize,
    [Parameter(ParameterSetName = 'Change')][double]$Right,
    [Parameter(ParameterSetName = 'Change')][Alias('Move')][double]$Forward,
    [Parameter(ParameterSetName = 'Change')][double]$Up,
    [Parameter(ParameterSetName = 'Change')][double]$Turn,
    [Parameter(ParameterSetName = 'Change')][Alias('Rotate')][double]$Orbit,
    [Parameter(ParameterSetName = 'Change')][double]$Tilt,
    [Parameter(ParameterSetName = 'Change')][double]$Zoom,
    [string]$Picture,
    [ValidateRange(2, 300)][int]$TimeoutSeconds = 30,
    [string]$RequestDirectory,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'

function Get-GameRequestDirectory {
    $found = @(foreach ($game in Get-CimInstance Win32_Process -Filter "Name='Railroader.exe'") {
        if ($game.CommandLine -notmatch '(?:^|\s)-homedir\s+(?:"([^"]+)"|(\S+))') { continue }
        $gameHome = "$($Matches[1])$($Matches[2])"
        foreach ($file in Get-ChildItem -Path "$gameHome\Mods\*\Info.json", "$gameHome\ModDev\*\Info.json" -ErrorAction SilentlyContinue) {
            try { $info = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json } catch { continue }
            if ($info.identifier -cne 'crankyant/gametest-camera-helper') { continue }
            $config = Join-Path $file.DirectoryName 'CameraHelper.config.json'
            if (Test-Path -LiteralPath $config) { (Get-Content -LiteralPath $config -Raw | ConvertFrom-Json).requestDirectory }
            else { Join-Path $file.DirectoryName 'Requests' }
        }
    })
    if ($found.Count -ne 1) { throw "Found $($found.Count) running games with the camera helper in their test home. Start one, or pass -RequestDirectory." }
    $found[0]
}
if (!$RequestDirectory) {
    if ($RunsRoot -or $env:GAMETEST_DATAROOT -or (Get-Variable -Name GameTestDataRoot -ValueOnly -ErrorAction SilentlyContinue)) {
        . (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
        $current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
        $deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
        if (!$deploy.ContainsKey('cameraHelper') -or !$deploy.cameraHelper.deployed) { throw 'The current run was started without -CameraHelper' }
        $RequestDirectory = $deploy.cameraHelper.requestDirectory
    } else { $RequestDirectory = Get-GameRequestDirectory }
}
$dir = [IO.Path]::GetFullPath($RequestDirectory, $PWD.ProviderPath)
if (!(Test-Path -LiteralPath $dir -PathType Container)) { throw "Request folder missing: $dir. Start the test game with the camera helper first." }

$body = [ordered]@{ schemaVersion = 1; id = [guid]::NewGuid().ToString('N'); issuedUtc = [DateTime]::UtcNow.ToString('o'); action = 'view' }
$fields = [ordered]@{
    X = 'x'; Y = 'y'; Z = 'z'; Yaw = 'yaw'; Pitch = 'pitch'; Distance = 'distance'; Right = 'right'; Forward = 'forward'; Up = 'up'
    Turn = 'turn'; Orbit = 'orbit'; Tilt = 'tilt'; Zoom = 'distanceFactor'; Preset = 'preset'
}
foreach ($name in $fields.Keys) { if ($PSBoundParameters.ContainsKey($name)) { $body[$fields[$name]] = $PSBoundParameters[$name] } }
if ($Center) {
    if (!$PictureSize) { throw 'Give -PictureSize with -Center: the width and height of the picture that you point at, such as -PictureSize 1280,720' }
    $body.center = @{ x = $Center[0] / $PictureSize[0]; y = $Center[1] / $PictureSize[1] }
}
if ($View) {
    $values = @{}
    foreach ($m in [regex]::Matches($View, '(?<k>[a-z]+)=(?<v>-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)')) { $values[$m.Groups['k'].Value] = [double]::Parse($m.Groups['v'].Value, [Globalization.CultureInfo]::InvariantCulture) }
    $missing = @('x', 'y', 'z', 'yaw', 'pitch', 'distance' | Where-Object { !$values.ContainsKey($_) })
    if ($missing.Count) { throw "View line lacks $($missing -join ', '): $View" }
    foreach ($k in 'x', 'y', 'z', 'yaw', 'pitch', 'distance') { $body[$k] = $values[$k] }
}
if ($Record) {
    if ($Picture) { throw '-Record takes no picture' }
    if (Test-Path -LiteralPath $Record) { throw "The file exists already: $Record" }
    $Record = [IO.Path]::GetFullPath($Record, $PWD.ProviderPath)
    if (!(Test-Path -LiteralPath (Split-Path $Record) -PathType Container)) { throw "Folder missing: $(Split-Path $Record)" }
    $body.action = 'record'; $body.seconds = $Seconds; $body.countdownSeconds = $CountdownSeconds
    $TimeoutSeconds = 90 + $CountdownSeconds + $Seconds
    Write-Host "Go to the game with Alt+Tab or a click on its title bar, not inside the view: that can select something. After the countdown it records $Seconds s; switching to another window ends it sooner."
}
elseif ($SavePreset) { $body.action = 'save-preset'; $body.name = $SavePreset }
elseif ($body.Count -eq 4) { $body.action = 'get' }
if ($Picture) {
    if ($SavePreset) { throw '-SavePreset takes no picture' }
    $body.picture = $true
}

$id = $body.id
$temp = Join-Path $dir "Camera-$id.tmp"
$result = Join-Path $dir "Camera-$id.result.json"
[IO.File]::WriteAllText($temp, ($body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "Camera-$id.request.json"))
$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (is the game loading? see CameraHelper.log beside the mod, or '[GameTest CameraHelper]' in the Player log): $result" }
if ($v.status -cne 'ok') { throw "Camera request rejected: $($v.error) ($result)" }
if ($Record) {
    Move-Item -LiteralPath $v.file -Destination $Record
    'Recorded {0} frames in {1} s; {2}: {3}' -f $v.frames, $v.durationSeconds.ToString([Globalization.CultureInfo]::InvariantCulture), $v.ended, $Record
    return
}
$notes = @(if ($v.ContainsKey('adjusted')) { $v.adjusted })
if ($Picture) {
    if ($v.ContainsKey('picture')) {
        Move-Item -LiteralPath $v.picture.file -Destination $Picture -Force
        $notes += "picture $($v.picture.width)x$($v.picture.height)"
    } else { $notes += "no picture: $($v.pictureError)" }
}
$note = if ($notes.Count) { ' (' + ($notes -join '; ') + ')' } else { '' }
'{0} [{1}{2}]{3}' -f $v.line, $v.camera, $(if ($v.followCar) { ", following $($v.followCar)" } else { '' }), $note
$result
