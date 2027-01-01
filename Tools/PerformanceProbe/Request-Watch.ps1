#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Starts or stops a PerformanceProbe activity watch for the current GameTest run.
#   Request-Watch.ps1 -Start -Scene BushnellWhittier -Path 'World/Large Scenery/Alarka Signs/Speed Sign'
#       prints the watch id once the probe has resolved exactly one object (or throws with the probe's rejection).
#   Request-Watch.ps1 -Stop -Id <id>
#       ends the watch, prints every activeSelf/activeInHierarchy transition and the result path.
# The probe samples the object in Update and LateUpdate of every frame until the stop request.
# The probe folder holds the result JSON.
[CmdletBinding(DefaultParameterSetName = 'Start')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Start')][switch]$Start,
    [Parameter(Mandatory, ParameterSetName = 'Start')][ValidateNotNullOrEmpty()][string]$Scene,
    [Parameter(Mandatory, ParameterSetName = 'Start')][ValidateNotNullOrEmpty()][string]$Path,
    [Parameter(Mandatory, ParameterSetName = 'Stop')][switch]$Stop,
    [Parameter(Mandatory, ParameterSetName = 'Stop')][ValidatePattern('^[a-f0-9]{32}$')][string]$Id,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe


if ($Start) {
    $Id = Send-GameTestRequest $dir Watch ([ordered]@{ action = 'start'; scene = $Scene; path = $Path }) -Alone
    $answer = Wait-GameTestAnswer @((Join-Path $dir "Watch-$Id.started.json"), (Join-Path $dir "Watch-$Id.result.json")) $TimeoutSeconds
    if ($answer.value.status -cne 'watching') { throw "Watch rejected: $($answer.value.error) ($($answer.path))" }
    "Watching ${Scene}:$Path from frame $($answer.value.startFrame); activeSelf=$($answer.value.initialState.activeSelf) activeInHierarchy=$($answer.value.initialState.activeInHierarchy)"
    "Stop with: & '$PSCommandPath' -Stop -Id $Id"
    $Id
    return
}

$result = Join-Path $dir "Watch-$Id.result.json"
if (Test-Path -LiteralPath $result) { throw "Watch $Id already has a result: $result" }
$null = Send-GameTestRequest $dir Watch @{ action = 'stop' } -Id $Id -Name stop
$answer = Wait-GameTestAnswer @($result, (Join-Path $dir "Watch-$Id.stop-rejected.json")) $TimeoutSeconds
$v = $answer.value
if ($answer.path -ne $result) { throw "Stop rejected: $($v.error) ($($answer.path))" }
$t = @($v.transitions)
'{0}:{1} {2}: {3} frames watched ({4}..{5}), {6} transitions, {7} with activeInHierarchy=true' -f $v.scene, $v.path, $v.status, $v.framesWatched, $v.startFrame, $v.endFrame, $t.Count, @($t | Where-Object { $_.activeInHierarchy -eq $true }).Count
foreach ($x in $t) { '  frame {0} {1,-6} {2} activeSelf {3}->{4} activeInHierarchy {5}->{6}{7}' -f $x.frame, $x.phase, $(if ($x.utc -is [datetime]) { $x.utc.ToUniversalTime().ToString('o') } else { $x.utc }),$x.previousActiveSelf, $x.activeSelf, $x.previousActiveInHierarchy, $x.activeInHierarchy, $(if ($x.destroyed) { ' DESTROYED' } else { '' }) }
$result
if ($v.status -cne 'complete') { throw "Watch $($v.status): $(@($v.errors) -join ' | ') ($result)" }
