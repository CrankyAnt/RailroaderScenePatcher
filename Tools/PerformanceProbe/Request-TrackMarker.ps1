#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one read-only track-marker registration snapshot for the current GameTest run (started with -Probe).
# Shows how many registrations Track.Graph holds for a marker id and where each one is (segment, end, distance). A milepost
# binding that leaves exactly one registration after two world loads shows as "exactly one registration" with its object alive.
#   Request-TrackMarker.ps1 -Marker Mdow
#       every registration of that marker id in Track.Graph
#   Request-TrackMarker.ps1 -Scene <scene> -Path '<hierarchy/path>'
#       the single TrackMarker on that object; its id is read, then that id's registrations are listed
# Prints the summary and returns the path to TrackMarker-<id>.result.json in the probe folder.
[CmdletBinding(DefaultParameterSetName = 'Marker')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Marker')][ValidatePattern('^[A-Za-z0-9_.-]{1,64}$')][string]$Marker,
    [Parameter(Mandatory, ParameterSetName = 'Scene')][ValidateNotNullOrEmpty()][string]$Scene,
    [Parameter(Mandatory, ParameterSetName = 'Scene')][ValidateNotNullOrEmpty()][string]$Path,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
. (Join-Path $PSScriptRoot 'Milepost-Summary.ps1')

$byMarker = $PSCmdlet.ParameterSetName -ceq 'Marker'
$answer = Invoke-GameTestRequest $dir TrackMarker ([ordered]@{
    marker = $byMarker ? $Marker : $null; scene = $byMarker ? $null : $Scene; path = $byMarker ? $null : $Path
}) $TimeoutSeconds -Alone
$v = $answer.value; $result = $answer.path

Format-TrackMarkerSummary -Summary (Get-TrackMarkerSummary -Result $v)
"result: $result"
