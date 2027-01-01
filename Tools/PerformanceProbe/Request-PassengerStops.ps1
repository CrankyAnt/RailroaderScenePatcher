#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one read-only passenger stop snapshot for the current GameTest run (started with -Probe).
# Per passenger stop: identifier, name, each span with its lower and upper ends (segment id, end, distance, world
# position) and its length; the passengerStop:<id>:<span> named locations PassengerStop.Initialize registers, with
# their positions; and each station agent of the station with its world position and rotation.
#   Request-PassengerStops.ps1 -Phase before [-Station <id>] [-Compare <earlier result.json>]
# -Station limits the stops to one identifier (rejected when none exists) and the agents to that station.
# -Compare marks each value same, DIFFERENT, new or gone against an earlier complete snapshot.
# Reads only. TrackSpan.Length may fill the span's own point cache; that is not game state.
# The probe folder holds the result JSON.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [ValidatePattern('^[A-Za-z0-9_.:-]{1,128}$')][string]$Station,
    [string]$Compare,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
$earlier = $null
if ($Compare) { $earlier = Get-Content -LiteralPath $Compare -Raw | ConvertFrom-Json -AsHashtable -DateKind String; if ($earlier.status -cne 'complete') { throw "Compare snapshot is not complete: $Compare" } }

$answer = Invoke-GameTestRequest $dir PassengerStops ([ordered]@{ phase = $Phase; station = $Station ? $Station : $null }) $TimeoutSeconds -Alone
$v = $answer.value; $result = $answer.path

function Num($x) { if ($null -eq $x) { 'null' } else { ([double]$x).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) } }
function Vec($a) { if ($null -eq $a) { 'null' } else { '({0})' -f ((@($a) | ForEach-Object { Num $_ }) -join ', ') } }
function Loc($l) { if ($null -eq $l) { 'null' } else { "segment $($l.segmentId) end $($l.end) distance $(Num $l.distance) position $(Vec $l.position)" } }
function Named($n) {
    if (-not $n.registered) { return 'not registered' }
    "intValue $($n.intValue), segment $($n.segmentId) end $($n.end) distance $(Num $n.distance), position $(Vec $n.position), objectIsThisStop $($n.objectIsThisStop)"
}
function Facts($snapshot) {
    $facts = [ordered]@{}
    foreach ($s in @($snapshot.stops)) {
        $facts["stop $($s.identifier) name"] = "$($s.name)"
        foreach ($sp in @($s.spans)) {
            $facts["stop $($s.identifier) span $($sp.id) length"] = Num $sp.length
            $facts["stop $($s.identifier) span $($sp.id) lower"] = Loc $sp.lower
            $facts["stop $($s.identifier) span $($sp.id) upper"] = Loc $sp.upper
        }
        foreach ($n in @($s.namedLocations)) { $facts["named $($n.id)"] = Named $n }
    }
    foreach ($a in @($snapshot.stationAgents)) {
        $facts["agent $($a.gameObjectPath)"] = "station $($a.stationId), map object $($a.mapObjectId), stop $($a.passengerStop), active $($a.activeInHierarchy), position $(Vec $a.position), rotation $(Vec $a.rotation), euler $(Vec $a.eulerAngles)"
    }
    $facts
}
$now = Facts $v
"passenger stops {0} frame {1}: {2} stops, {3} station agents, status {4}" -f $Phase, $v.frame, $v.stopCount, $v.stationAgentCount, $v.status
foreach ($s in @($v.stops)) {
    "stop $($s.identifier) ($($s.name)): $($s.spanCount) spans"
    foreach ($sp in @($s.spans)) {
        "  span $($sp.id): length $(Num $sp.length)"
        "    lower: $(Loc $sp.lower)"
        "    upper: $(Loc $sp.upper)"
    }
    foreach ($n in @($s.namedLocations)) { "  named $($n.id): $(Named $n)" }
}
foreach ($a in @($v.stationAgents)) { "station agent $($a.mapObjectId) station $($a.stationId): $(Vec $a.position) rotation $(Vec $a.rotation) euler $(Vec $a.eulerAngles) ($($a.gameObjectPath))" }
if ($earlier) {
    $then = Facts $earlier
    "Compared with $($earlier.request.phase) ($Compare):"
    foreach ($k in @($then.Keys) + @($now.Keys) | Select-Object -Unique) {
        $a = $then[$k]; $b = $now[$k]
        $verdict = if ($a -ceq $b) { 'same' } elseif ($null -eq $a) { 'new' } elseif ($null -eq $b) { 'gone' } else { 'DIFFERENT' }
        '  {0,-9} {1}' -f $verdict, $k
    }
}
$result
if ($v.status -cne 'complete') { throw "Passenger stops snapshot $($v.status) ($result)" }
