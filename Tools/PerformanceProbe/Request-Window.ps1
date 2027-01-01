#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one PerformanceProbe window. Frames mode prints a frame summary. Timed mode also reports call counts
# and durations for patched methods. -Counters records the named counters and steps of the frame loop for every frame;
# Request-Counters.ps1 lists the names. The probe folder holds the result JSON.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [Parameter(Mandatory)][ValidateSet('frames', 'timed')][string]$Mode,
    [Parameter(Mandatory)][ValidateRange('Positive')][int]$DurationSeconds,
    [ValidateCount(0, 512)][string[]]$Counters = @(),
    # How long the probe may take to pick the request up (it polls about four times a second while a world is loaded),
    # and how long after pickup, beyond the window itself, it may take to patch the timed methods and write the result.
    [ValidateRange(1, 600)][int]$PickupSeconds = 30,
    [ValidateRange(1, 600)][int]$MarginSeconds = 90,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'WindowSecondsLimit.ps1')
if ($DurationSeconds -gt $WindowSecondsLimit) { throw "-DurationSeconds is $DurationSeconds, above the probe's $WindowSecondsLimit s limit" }
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
$body = [ordered]@{ phase = $Phase; mode = $Mode; durationSeconds = $DurationSeconds }
if ($Counters.Count) { $body.counters = $Counters }
$id = Send-GameTestRequest $dir Performance $body -Alone
Wait-GameTestPickup $dir Performance $id $PickupSeconds
$answer = Wait-GameTestAnswer (Join-Path $dir "Performance-$id.result.json") ($DurationSeconds + $MarginSeconds) 'result of the window'
$v = $answer.value; $result = $answer.path
if ($v.status -cne 'complete') { throw "Window $($v.status): $($v.error) $(@($v.errors) -join ' | ') ($result)" }
$ms = @($v.frames | Select-Object -Skip 1 | ForEach-Object { $_[2] * 1000.0 / $v.frequency } | Sort-Object)
$pick = { param($q) if ($ms.Count) { $ms[[Math]::Max(0, [int][Math]::Ceiling($q * $ms.Count) - 1)] } else { 0 } }
# A probe build with per-method totals counts every call; an older build only the calls it kept.
$totals = $v.ContainsKey('methods') ? @($v.methods) : $null
$timedCalls = $totals -ne $null ? ($totals | ForEach-Object { [long]$_.calls } | Measure-Object -Sum).Sum : @($v.calls).Count
'{0} {1} {2}s: {3} frames, median {4:0.0} ms, p95 {5:0.0} ms, max {6:0.0} ms, {7} timed calls' -f $Phase, $Mode, $DurationSeconds, $v.frames.Count, (& $pick 0.5), (& $pick 0.95), ($ms | Select-Object -Last 1), [long]$timedCalls
# Timed windows: count and duration per patched method (call counts for SceneHierarchy.LoadedAt, TrackMarkerFamily.Resolve and others).
if ($Mode -ceq 'timed' -and $totals -ne $null) {
    $inv = [Globalization.CultureInfo]::InvariantCulture
    foreach ($t in $totals) {
        '  {0}: {1} calls, total {2} ms, max {3} ms{4}' -f $t.method, $t.calls, ([double]$t.totalTicks * 1000.0 / $v.frequency).ToString('0.00', $inv), ([double]$t.maxTicks * 1000.0 / $v.frequency).ToString('0.00', $inv), $(if ($t.threw) { ", $($t.threw) threw" } else { '' })
    }
    if ($v.omittedCallRecords) { "  $($v.omittedCallRecords) calls counted in the totals without a call record" }
    $missing = @($v.initialChallenge.missingOptionalTargets | Where-Object { $_ })
    if ($missing.Count) { "  optional targets not in this build (not timed): $($missing -join ', ')" }
} elseif ($Mode -ceq 'timed') {
    $inv = [Globalization.CultureInfo]::InvariantCulture
    foreach ($g in @($v.calls) | Group-Object { $_.method } | Sort-Object Count -Descending) {
        $durations = @($g.Group | ForEach-Object { [double]$_.durationTicks * 1000.0 / $v.frequency })
        $errors = @($g.Group | Where-Object { $_.error }).Count
        '  {0}: {1} calls, total {2} ms, max {3} ms{4}' -f $g.Name, $g.Count, ($durations | Measure-Object -Sum).Sum.ToString('0.00', $inv), ($durations | Measure-Object -Maximum).Maximum.ToString('0.00', $inv), $(if ($errors) { ", $errors threw" } else { '' })
    }
    $missing = @($v.initialChallenge.missingOptionalTargets | Where-Object { $_ })
    if ($missing.Count) { "  optional targets not in this build (not timed): $($missing -join ', ')" }
}
$result
