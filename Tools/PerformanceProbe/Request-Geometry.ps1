#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one read-only PerformanceProbe geometry snapshot of a scene object for the current GameTest run.
#   Request-Geometry.ps1 -Phase before -Scene <scene> -Path '<hierarchy/path>' [-Compare <earlier result.json>]
# Prints, per node of the object and its generated children: child count, per MeshFilter the vertex count and
# SHA-256 of the local vertex positions, per Renderer the world bounds, and for a curve-mesh builder (crossing pad)
# the culling sphere as the native culling token holds it. -Compare reports which of those values differ from an
# earlier snapshot. The probe folder holds the result JSON.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Scene,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Path,
    [string]$Compare,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
$earlier = $null
if ($Compare) { $earlier = Get-Content -LiteralPath $Compare -Raw | ConvertFrom-Json -AsHashtable -DateKind String; if ($earlier.status -cne 'complete') { throw "Compare snapshot is not complete: $Compare" } }

$answer = Invoke-GameTestRequest $dir Geometry ([ordered]@{ phase = $Phase; scene = $Scene; path = $Path }) $TimeoutSeconds -Alone
$v = $answer.value; $result = $answer.path

function Num($x) { ([double]$x).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }
function Vec($a) { if ($null -eq $a) { 'null' } else { '({0})' -f ((@($a) | ForEach-Object { Num $_ }) -join ', ') } }
function Facts($snapshot) {
    $facts = [ordered]@{}
    foreach ($n in @($snapshot.nodes)) {
        $facts["$($n.path) childCount"] = "$($n.childCount)"
        $i = 0; foreach ($m in @($n.meshFilters)) { $facts["$($n.path) mesh[$i]"] = "$($m.vertexCount) vertices sha256 $($m.vertexSha256)"; $i++ }
        $i = 0; foreach ($r in @($n.renderers)) { $facts["$($n.path) renderer[$i]"] = "center $(Vec $r.worldBoundsCenter) extents $(Vec $r.worldBoundsExtents) enabled $($r.enabled)"; $i++ }
    }
    foreach ($c in @($snapshot.culling)) {
        $t = $c.token
        $facts["$($c.object) culling"] = if ($null -eq $t) { 'no token' } elseif ($t.ContainsKey('sphereError')) { "token $($t.index) removed=$($t.isRemoved): $($t.sphereError)" } else { "sphere $(Vec $t.sphereCenter) r $(Num $t.sphereRadius); builder $(Vec $c.expectedSphereCenter) r $(Num $c.boundsRadius); aligned $($t.aligned) pending $($t.pendingUpdate) removed $($t.isRemoved)" }
    }
    $facts
}
$now = Facts $v
'{0} {1}:{2} frame {3}: {4} nodes, {5} curve-mesh builders, status {6}' -f $Phase, $v.scene, $v.path, $v.frame, $v.nodeCount, @($v.culling).Count, $v.status
foreach ($k in $now.Keys) { '  {0}: {1}' -f $k, $now[$k] }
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
if ($v.status -cne 'complete') { throw "Geometry snapshot $($v.status): $(@($v.errors) -join ' | ') ($result)" }
