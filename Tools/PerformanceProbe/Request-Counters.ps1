#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the PerformanceProbe folder (probe.outputDirectory).
#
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
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe or -Baseline' }
$dir = $deploy.probe.outputDirectory
if (@(Get-ChildItem -LiteralPath $dir -Filter 'Counters-*.request.json').Count) { throw "A counters request is already pending in $dir" }
$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "Counters-$id.tmp"
$result = Join-Path $dir "Counters-$id.result.json"
[IO.File]::WriteAllText($temp, ([ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('o') } | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "Counters-$id.request.json"))
$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $result" }
if ($v.status -cne 'complete') { throw "Counters request $($v.status): $($v.error) ($result)" }
$v.counters | Where-Object { !$Unit -or $_.unit -ceq $Unit }
