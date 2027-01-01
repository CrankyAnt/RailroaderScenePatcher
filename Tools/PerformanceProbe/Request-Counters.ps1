#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Lists what -Counters of Request-Window.ps1 and Request-FlightCheck.ps1 can record: the counters that this build of
# the game offers, and the steps of its frame loop.
#   Request-Counters.ps1 [-Unit TimeNanoseconds]
# Returns one object with name, unit and category per counter. A step has a name such as
# loop:PostLateUpdate.PlayerUpdateCanvases and the category 'frame loop'; its value is the main thread's time from the
# start to the end of that step, waiting included.
param(
    [string]$Unit,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
$answer = Invoke-GameTestRequest $dir Counters ([ordered]@{}) $TimeoutSeconds -Alone
$v = $answer.value; $result = $answer.path
if ($v.status -cne 'complete') { throw "Counters request $($v.status): $($v.error) ($result)" }
$v.counters | Where-Object { !$Unit -or $_.unit -ceq $Unit } | ForEach-Object { [pscustomobject]$_ }
