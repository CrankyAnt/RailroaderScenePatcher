#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the CameraHelper folder (cameraHelper.requestDirectory).
#
# Script control of the GameTest camera helper for the current GameTest run (started with -CameraHelper).
#   Request-Camera.ps1 -Get
#   Request-Camera.ps1 -Set -X <x> -Y <y> -Z <z> -Yaw <deg> -Pitch <deg> -Distance <m>
#   Request-Camera.ps1 -View 'camera x=4106.889 y=529 z=5269.223 yaw=70 pitch=20 distance=40'   (a "Copy view" line)
#   Request-Camera.ps1 -Preset <name>        Request-Camera.ps1 -SavePreset <name>
#   Request-Camera.ps1 -Rotate <deg>  -Tilt <deg>  -Zoom <factor>  -Move <m>
# Coordinates are game coordinates of the strategy camera's ground target. Yaw is the view heading, pitch the
# downward angle (game limits -30..90), distance the camera distance (game limits 1..500). -Zoom multiplies the
# distance (0.9 = 10% closer). Every call prints the resulting view as one line and returns the result path.
[CmdletBinding(DefaultParameterSetName = 'Get')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Get')][switch]$Get,
    [Parameter(Mandatory, ParameterSetName = 'Set')][switch]$Set,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$X,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$Y,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$Z,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$Yaw,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$Pitch,
    [Parameter(Mandatory, ParameterSetName = 'Set')][double]$Distance,
    [Parameter(Mandatory, ParameterSetName = 'View')][string]$View,
    [Parameter(Mandatory, ParameterSetName = 'Preset')][string]$Preset,
    [Parameter(Mandatory, ParameterSetName = 'SavePreset')][string]$SavePreset,
    [Parameter(Mandatory, ParameterSetName = 'Rotate')][double]$Rotate,
    [Parameter(Mandatory, ParameterSetName = 'Tilt')][double]$Tilt,
    [Parameter(Mandatory, ParameterSetName = 'Zoom')][double]$Zoom,
    [Parameter(Mandatory, ParameterSetName = 'Move')][double]$Move,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$deploy.ContainsKey('cameraHelper') -or !$deploy.cameraHelper.deployed) { throw 'The current run was started without -CameraHelper' }
$dir = $deploy.cameraHelper.requestDirectory

$body = [ordered]@{ schemaVersion = 1; id = [guid]::NewGuid().ToString('N'); issuedUtc = [DateTime]::UtcNow.ToString('o') }
switch ($PSCmdlet.ParameterSetName) {
    'Get' { $body.action = 'get' }
    'Set' { $body.action = 'set'; $body.x = $X; $body.y = $Y; $body.z = $Z; $body.yaw = $Yaw; $body.pitch = $Pitch; $body.distance = $Distance }
    'View' {
        $values = @{}
        foreach ($m in [regex]::Matches($View, '(?<k>[a-z]+)=(?<v>-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)')) { $values[$m.Groups['k'].Value] = [double]::Parse($m.Groups['v'].Value, [Globalization.CultureInfo]::InvariantCulture) }
        $missing = @('x', 'y', 'z', 'yaw', 'pitch', 'distance' | Where-Object { !$values.ContainsKey($_) })
        if ($missing.Count) { throw "View line lacks $($missing -join ', '): $View" }
        $body.action = 'set'; foreach ($k in 'x', 'y', 'z', 'yaw', 'pitch', 'distance') { $body[$k] = $values[$k] }
    }
    'Preset' { $body.action = 'preset'; $body.name = $Preset }
    'SavePreset' { $body.action = 'save-preset'; $body.name = $SavePreset }
    'Rotate' { $body.action = 'rotate'; $body.degrees = $Rotate }
    'Tilt' { $body.action = 'tilt'; $body.degrees = $Tilt }
    'Zoom' { $body.action = 'zoom'; $body.factor = $Zoom }
    'Move' { $body.action = 'move'; $body.distance = $Move }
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
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? see the Player log for '[GameTest CameraHelper]'): $result" }
if ($v.status -cne 'ok') { throw "Camera request rejected: $($v.error) ($result)" }
$note = if ($v.ContainsKey('adjusted') -and @($v.adjusted).Count) { ' (' + (@($v.adjusted) -join '; ') + ')' } else { '' }
'{0} [{1}{2}]{3}' -f $v.line, $v.camera, $(if ($v.followCar) { ", following $($v.followCar)" } else { '' }), $note
$result
