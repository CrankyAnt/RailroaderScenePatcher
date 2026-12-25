#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the PerformanceProbe folder (probe.outputDirectory).
#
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
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory
if (@(Get-ChildItem -LiteralPath $dir -Filter 'Performance-*.request.json').Count) { throw "A request is already pending in $dir" }
$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "Performance-$id.tmp"
$result = Join-Path $dir "Performance-$id.result.json"
$body = [ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('o'); phase = $Phase; mode = $Mode; durationSeconds = $DurationSeconds }
if ($Counters.Count) { $body.counters = $Counters }
$body = $body | ConvertTo-Json -Compress
[IO.File]::WriteAllText($temp, $body, [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "Performance-$id.request.json"))
$request = Join-Path $dir "Performance-$id.request.json"
# The probe deletes the request when it picks it up, then records the window and writes the result in one go; a large
# result can take a while to write, and a file still being written does not parse yet. The wait runs from pickup.
$until = [DateTime]::UtcNow.AddSeconds($PickupSeconds)
while ((Test-Path -LiteralPath $request -PathType Leaf) -and !(Test-Path -LiteralPath $result -PathType Leaf) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 100 }
if ((Test-Path -LiteralPath $request -PathType Leaf) -and !(Test-Path -LiteralPath $result -PathType Leaf)) {
    Remove-Item -LiteralPath $request -ErrorAction SilentlyContinue
    throw "The probe did not pick the request up within $PickupSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $request"
}
$until = [DateTime]::UtcNow.AddSeconds($DurationSeconds + $MarginSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No result within $($DurationSeconds + $MarginSeconds) s after the probe picked the request up (see the Player log for '[GameTest PerformanceProbe]'): $result" }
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
