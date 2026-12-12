#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the PerformanceProbe folder (probe.outputDirectory).
#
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
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory

function Send([string]$RequestId, [string]$Suffix, $Body) {
    $temp = Join-Path $dir "Watch-$RequestId.tmp"
    [IO.File]::WriteAllText($temp, ($Body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temp, (Join-Path $dir "Watch-$RequestId$Suffix"))
}
function Wait-Answer([string[]]$Paths) {
    $until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $until) {
        foreach ($p in $Paths) { if (Test-Path -LiteralPath $p -PathType Leaf) { try { return @{ path = $p; value = (Get-Content -LiteralPath $p -Raw | ConvertFrom-Json -AsHashtable) } } catch { } } }
        Start-Sleep -Milliseconds 200
    }
    throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $($Paths -join ', ')"
}
$utc = [DateTime]::UtcNow.ToString('o')

if ($Start) {
    if (@(Get-ChildItem -LiteralPath $dir -Filter 'Watch-*.request.json').Count) { throw "A watch request is already pending in $dir" }
    $Id = [guid]::NewGuid().ToString('N')
    Send $Id '.request.json' ([ordered]@{ schemaVersion = 1; id = $Id; issuedUtc = $utc; action = 'start'; scene = $Scene; path = $Path })
    $answer = Wait-Answer @((Join-Path $dir "Watch-$Id.started.json"), (Join-Path $dir "Watch-$Id.result.json"))
    if ($answer.value.status -cne 'watching') { throw "Watch rejected: $($answer.value.error) ($($answer.path))" }
    "Watching ${Scene}:$Path from frame $($answer.value.startFrame); activeSelf=$($answer.value.initialState.activeSelf) activeInHierarchy=$($answer.value.initialState.activeInHierarchy)"
    "Stop with: & '$PSCommandPath' -Stop -Id $Id"
    $Id
    return
}

$result = Join-Path $dir "Watch-$Id.result.json"
if (Test-Path -LiteralPath $result) { throw "Watch $Id already has a result: $result" }
Send $Id '.stop.json' ([ordered]@{ schemaVersion = 1; id = $Id; issuedUtc = $utc; action = 'stop' })
$answer = Wait-Answer @($result, (Join-Path $dir "Watch-$Id.stop-rejected.json"))
$v = $answer.value
if ($answer.path -ne $result) { throw "Stop rejected: $($v.error) ($($answer.path))" }
$t = @($v.transitions)
'{0}:{1} {2}: {3} frames watched ({4}..{5}), {6} transitions, {7} with activeInHierarchy=true' -f $v.scene, $v.path, $v.status, $v.framesWatched, $v.startFrame, $v.endFrame, $t.Count, @($t | Where-Object { $_.activeInHierarchy -eq $true }).Count
foreach ($x in $t) { '  frame {0} {1,-6} {2} activeSelf {3}->{4} activeInHierarchy {5}->{6}{7}' -f $x.frame, $x.phase, $(if ($x.utc -is [datetime]) { $x.utc.ToUniversalTime().ToString('o') } else { $x.utc }),$x.previousActiveSelf, $x.activeSelf, $x.previousActiveInHierarchy, $x.activeInHierarchy, $(if ($x.destroyed) { ' DESTROYED' } else { '' }) }
$result
if ($v.status -cne 'complete') { throw "Watch $($v.status): $(@($v.errors) -join ' | ') ($result)" }
