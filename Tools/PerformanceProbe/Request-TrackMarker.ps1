#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one read-only track-marker registration snapshot for the current GameTest run (started with -Probe).
# Shows how many registrations Track.Graph holds for a marker id and where each one is (segment, end, distance). A milepost
# binding that leaves exactly one registration after two world loads shows as "exactly one registration" with its object alive.
#   Request-TrackMarker.ps1 -Marker Mdow
#       every registration of that marker id in Track.Graph
#   Request-TrackMarker.ps1 -Scene <scene> -Path '<hierarchy/path>'
#       the single TrackMarker on that object; its id is read, then that id's registrations are listed
# Prints the summary and returns the result path. The result is Runs/<run>/probe/TrackMarker-<id>.result.json, which
# GameTest.ps1 Collect copies with the rest of the Probe folder. Summary logic: Milepost-Summary.ps1 (checked by Test-MilepostSummary.ps1).
[CmdletBinding(DefaultParameterSetName = 'Marker')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Marker')][ValidatePattern('^[A-Za-z0-9_.-]{1,64}$')][string]$Marker,
    [Parameter(Mandatory, ParameterSetName = 'Scene')][ValidateNotNullOrEmpty()][string]$Scene,
    [Parameter(Mandatory, ParameterSetName = 'Scene')][ValidateNotNullOrEmpty()][string]$Path,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    # The GameTest Runs folder that holds current.json.
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
if (!$RunsRoot) {
    if (!$env:GAMETEST_DATAROOT) { throw 'Pass -RunsRoot or set GAMETEST_DATAROOT.' }
    $RunsRoot = Join-Path $env:GAMETEST_DATAROOT 'Runs'
}
. (Join-Path $PSScriptRoot 'Milepost-Summary.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory
if (@(Get-ChildItem -LiteralPath $dir -Filter 'TrackMarker-*.request.json').Count) { throw "A track marker request is already pending in $dir" }

$byMarker = $PSCmdlet.ParameterSetName -ceq 'Marker'
$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "TrackMarker-$id.tmp"
$result = Join-Path $dir "TrackMarker-$id.result.json"
$body = [ordered]@{
    schemaVersion = 1
    id            = $id
    issuedUtc     = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture)
    marker        = $(if ($byMarker) { $Marker } else { $null })
    scene         = $(if ($byMarker) { $null } else { $Scene })
    path          = $(if ($byMarker) { $null } else { $Path })
} | ConvertTo-Json -Depth 4 -Compress
[IO.File]::WriteAllText($temp, $body, [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "TrackMarker-$id.request.json"))

$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $result" }
if ($v['status'] -ceq 'rejected') { throw "Track marker request rejected: $($v['error']) ($result)" }

Format-TrackMarkerSummary -Summary (Get-TrackMarkerSummary -Result $v)
"result: $result"
