#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the probe and camera folders (probe.outputDirectory and cameraHelper.requestDirectory).
#
# Measures frame times while the strategy camera flies a recorded route at its recorded speed, and for some seconds
# before and after the flight.
#   Request-FlightCheck.ps1 -Phase <name> -RouteCsv <path> [-Mode frames|timed] [-Drive set|input] [-FrameLimit game|off]
# The route CSV has a header row with the columns utc (HH:mm:ss.fff), x, y, z, yaw, pitch and distance, one row per
# recorded camera view; other columns are ignored. Rows before the first and after the last move of -StillMeters or
# more are dropped, so the route starts and ends where the camera started and stopped moving.
# A recording of Request-Camera.ps1 -Record also has pointerX and pointerY. It plays whole and with -Drive set: at every
# moment the recorded view and pointer place. The script then first waits until you go to the game with Alt+Tab or a
# click on its title bar. A click inside the view can select something and change what the flight measures.
# -Drive set sets the camera's view every frame. -Drive input hands the route to the game's own camera movement,
# as holding the movement keys does. -Mode timed also times the product's methods, which itself costs frame time;
# compare frame times between frames windows, and use timed windows to see where the time goes.
# -FrameLimit off lifts the game's frame limit and VSync for the window. It also records main thread, render thread and
# GPU time, and whether the game had focus.
# -Counters records the named counters and steps of the frame loop for every frame; Request-Counters.ps1 lists the names.
# -Phase is a free name for the flight.
# The script first sets the camera to the route's start and waits -SettleSeconds. The camera then holds the start for
# -LeadSeconds, flies the route, and stays at its end for the rest of the window (-TailSeconds, by default 8 or what
# the longest window leaves).
# The probe folder holds FlightCheck-<id>.json: frame times per phase and per second, the slowest frames with the
# timed calls in them, and the timed methods. Seconds count from the start of the flight. Its window.result names the
# file with the raw numbers: every frame, the counters per frame, and per method the calls and time per second.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [Parameter(Mandatory)][string]$RouteCsv,
    [ValidateSet('frames', 'timed')][string]$Mode = 'frames',
    [ValidateSet('set', 'input')][string]$Drive,
    [ValidateSet('game', 'off')][string]$FrameLimit = 'game',
    [ValidateCount(0, 512)][string[]]$Counters = @(),
    [ValidateRange(0.5, 10)][double]$LeadSeconds = 2,
    [ValidateRange(0, 20)][double]$TailSeconds = 8,
    [ValidateRange(0, 60)][double]$SettleSeconds = 5,
    [ValidateRange(0.01, 100)][double]$StillMeters = 1,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

# 1. The route: recorded rows, trimmed to the moving part, as [seconds, x, y, z, yaw, pitch, distance].
$rows = @(Import-Csv -LiteralPath $RouteCsv | Where-Object { $_.x -ne 'ERROR' })
if ($rows.Count -lt 2) { throw "The route needs at least two rows: $RouteCsv" }
$recorded = $null -ne $rows[0].PSObject.Properties['pointerX']
if (!$Drive) { $Drive = $recorded ? 'set' : 'input' }
if ($recorded -and $Drive -cne 'set') { throw 'A recording plays with -Drive set' }
$columns = @('x', 'y', 'z', 'yaw', 'pitch', 'distance') + @(if ($recorded) { 'pointerX', 'pointerY' })
$parsed = [Collections.Generic.List[double[]]]::new(); $dayOffset = 0.0; $last = $null
foreach ($row in $rows) {
    $seconds = [TimeSpan]::ParseExact($row.utc, 'hh\:mm\:ss\.FFFFFFF', $inv).TotalSeconds + $dayOffset
    if ($null -ne $last -and $seconds -le $last) { $dayOffset += 86400; $seconds += 86400 }
    $last = $seconds
    $parsed.Add([double[]](@($seconds) + @(foreach ($column in $columns) { [double]::Parse($row.$column, $inv) })))
}
$first = -1; $final = -1
if ($recorded) { $first = 0; $final = $parsed.Count - 1 }
else {
    for ($i = 1; $i -lt $parsed.Count; $i++) {
        $dx = $parsed[$i][1] - $parsed[$i - 1][1]; $dz = $parsed[$i][3] - $parsed[$i - 1][3]
        if ([Math]::Sqrt($dx * $dx + $dz * $dz) -ge $StillMeters) { if ($first -lt 0) { $first = $i - 1 }; $final = $i }
    }
}
if ($first -lt 0) { throw "The camera never moves $StillMeters m or more between two rows of $RouteCsv" }
$flight = $parsed.GetRange($first, $final - $first + 1)
$flightSeconds = $flight[$flight.Count - 1][0] - $flight[0][0]
$meters = 0.0
for ($i = 1; $i -lt $flight.Count; $i++) { $dx = $flight[$i][1] - $flight[$i - 1][1]; $dz = $flight[$i][3] - $flight[$i - 1][3]; $meters += [Math]::Sqrt($dx * $dx + $dz * $dz) }
# The camera holds the start view for the lead, then flies. The points are JSON text already here, because writing
# thousands of them takes longer than the lead.
$point = { param($Seconds, $Values) '[' + ((@($Seconds) + $Values[1..($Values.Count - 1)] | ForEach-Object { $_.ToString('R', $inv) }) -join ',') + ']' }
$points = '[' + ((@(& $point 0.0 $flight[0]) + @(foreach ($p in $flight) { & $point ($p[0] - $flight[0][0] + $LeadSeconds) $p })) -join ',') + ']'
$routeSeconds = $LeadSeconds + $flightSeconds
. (Join-Path $PSScriptRoot 'WindowSecondsLimit.ps1')
if (!$PSBoundParameters.ContainsKey('TailSeconds')) { $TailSeconds = [Math]::Clamp($WindowSecondsLimit - 0.5 - $routeSeconds, 0.0, $TailSeconds) }
$windowSeconds = [int][Math]::Ceiling([Math]::Round(0.5 + $routeSeconds + $TailSeconds, 6))
if ($windowSeconds -gt $WindowSecondsLimit) { throw "Lead, flight ($([Math]::Round($flightSeconds, 1)) s) and tail need a $windowSeconds s window, above the probe's $WindowSecondsLimit s limit. Use a shorter -TailSeconds or -LeadSeconds, or a shorter route." }

. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$runDir = $current.runDirectory
$deploy = Get-Content -LiteralPath (Join-Path $runDir 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe or -Baseline' }
if (!$deploy.ContainsKey('cameraHelper') -or !$deploy.cameraHelper.deployed) { throw 'The current run was started without -CameraHelper; the flight check drives the camera through it' }
$probeDir = $deploy.probe.outputDirectory; $cameraDir = $deploy.cameraHelper.requestDirectory
$isBaseline = [bool]($deploy.ContainsKey('baseline') -and $deploy.baseline -and $deploy.baseline.enabled)
if (@(Get-ChildItem -LiteralPath $probeDir -Filter 'Performance-*.request.json').Count) { throw "A probe window request is already pending in $probeDir" }
if (@(Get-ChildItem -LiteralPath $cameraDir -Filter 'Camera-*.request.json').Count) { throw "A camera request is already pending in $cameraDir" }

function Read-Json([string]$Path) { Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable -DateKind String }
function Send([string]$Dir, [string]$Prefix, $Body, [string]$Points) {
    $temp = Join-Path $Dir "$Prefix-$($Body.id).tmp"
    $json = $Body | ConvertTo-Json -Compress -Depth 5
    if ($Points) { $json = $json.Substring(0, $json.Length - 1) + ',"points":' + $Points + '}' }
    [IO.File]::WriteAllText($temp, $json, [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temp, (Join-Path $Dir "$Prefix-$($Body.id).request.json"))
}
function Wait-File([string]$Path, [double]$Seconds, [string]$What) {
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ([DateTime]::UtcNow -lt $until) { if (Test-Path -LiteralPath $Path -PathType Leaf) { try { return Read-Json $Path } catch { } }; Start-Sleep -Milliseconds 100 }
    throw "No $What within $Seconds s: $Path"
}

# 2. The camera goes to the start of the route; the scene around it gets time to load.
$startLine = @(& (Join-Path $PSScriptRoot '../CameraHelper/Request-Camera.ps1') -Set -X $flight[0][1] -Y $flight[0][2] -Z $flight[0][3] -Yaw $flight[0][4] -Pitch $flight[0][5] -Distance $flight[0][6] -RunsRoot $RunsRoot)[0]
if ($recorded) {
    Write-Host 'Go to the game with Alt+Tab or a click on its title bar, not inside the view: that can select something. Then leave the mouse alone until the flight ends.'
    $until = [DateTime]::UtcNow.AddSeconds(120)
    while (!(Read-Json @(& (Join-Path $PSScriptRoot '../CameraHelper/Request-Camera.ps1') -Get -RunsRoot $RunsRoot)[1]).focused) {
        if ([DateTime]::UtcNow -gt $until) { throw 'The game got no focus within 120 s' }
        Start-Sleep -Milliseconds 300
    }
}
if ($SettleSeconds -gt 0) { Start-Sleep -Milliseconds ([int]($SettleSeconds * 1000)) }

# 3. Probe window. The probe deletes the request when it takes it and, in a timed window, then patches the product's
# methods on the game's main thread before it records. The camera helper answers on that same thread, so its answer
# to a plain read shows that the window records.
$windowId = [guid]::NewGuid().ToString('N')
$windowRequestPath = Join-Path $probeDir "Performance-$windowId.request.json"
$windowResultPath = Join-Path $probeDir "Performance-$windowId.result.json"
$windowRequest = [ordered]@{ schemaVersion = 1; id = $windowId; issuedUtc = [DateTime]::UtcNow.ToString('o'); phase = $Phase; mode = $Mode; durationSeconds = $windowSeconds }
if ($FrameLimit -ceq 'off') { $windowRequest.frameLimit = 'off' }
if ($Counters.Count) { $windowRequest.counters = $Counters }
Send $probeDir 'Performance' $windowRequest
$until = [DateTime]::UtcNow.AddSeconds(30)
while ((Test-Path -LiteralPath $windowRequestPath) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 50 }
if (Test-Path -LiteralPath $windowRequestPath) { Remove-Item -LiteralPath $windowRequestPath -ErrorAction SilentlyContinue; throw 'The probe did not take the window request within 30 s (world loaded? probe disabled? see the Player log)' }
if (Test-Path -LiteralPath $windowResultPath) { $w = Read-Json $windowResultPath; throw "Probe window rejected: $($w.error) $(@($w.errors) -join ' | ')" }
$readId = [guid]::NewGuid().ToString('N')
Send $cameraDir 'Camera' ([ordered]@{ schemaVersion = 1; id = $readId; issuedUtc = [DateTime]::UtcNow.ToString('o'); action = 'get' })
$null = Wait-File (Join-Path $cameraDir "Camera-$readId.result.json") 120 'camera answer after the window started'
if (Test-Path -LiteralPath $windowResultPath) { $w = Read-Json $windowResultPath; throw "Probe window ended before the flight: $($w.status) $($w.error) $(@($w.errors) -join ' | ')" }

# 4. The route.
$routeId = [guid]::NewGuid().ToString('N')
$routeResultPath = Join-Path $cameraDir "Camera-$routeId.result.json"
Send $cameraDir 'Camera' ([ordered]@{ schemaVersion = 1; id = $routeId; issuedUtc = [DateTime]::UtcNow.ToString('o'); action = 'route'; drive = $Drive }) $points

# 5. Results.
$cam = Wait-File $routeResultPath ($routeSeconds + 30) 'camera route result'
if ($cam.status -cne 'ok') { Write-Host "The route stopped: $($cam.error). The window records on until its end." }
$win = Wait-File $windowResultPath ($windowSeconds + 120) 'probe window result'

# What the player did with the camera in one second of the recording.
function Get-CameraWork([int]$Second) {
    if ($Second -lt 0) { return $null }
    $from = $script:nextRow
    while ($script:nextRow -lt $flight.Count -and $flight[$script:nextRow][0] - $flight[0][0] -lt $Second + 1) { $script:nextRow++ }
    if ($script:nextRow -eq $from) { return $null }
    $moved = 0.0; $turned = 0.0; $a = $flight[$from]; $b = $flight[[Math]::Min($script:nextRow, $flight.Count - 1)]
    for ($i = $from + 1; $i -le [Math]::Min($script:nextRow, $flight.Count - 1); $i++) {
        $p = $flight[$i - 1]; $q = $flight[$i]
        $moved += [Math]::Sqrt([Math]::Pow($q[1] - $p[1], 2) + [Math]::Pow($q[3] - $p[3], 2))
        $turned += [Math]::Abs([Math]::IEEERemainder($q[4] - $p[4], 360))
    }
    [string]::Format($inv, 'at x={0:0} z={1:0}, moves {2:0} m, turns {3:0} degrees, pitch {4:0} to {5:0}, distance {6:0} to {7:0} m', $a[1], $a[3], $moved, $turned, $a[5], $b[5], $a[6], $b[6])
}
$nextRow = 0
function Round3($v) { if ($null -eq $v) { $null } else { [Math]::Round([double]$v, 3) } }
function Stats($list) {
    $ms = @($list | ForEach-Object { $_.ms } | Sort-Object)
    if (!$ms.Count) { return [ordered]@{ frames = 0 } }
    $pick = { param($q) $ms[[Math]::Max(0, [int][Math]::Ceiling($q * $ms.Count) - 1)] }
    $sum = ($ms | Measure-Object -Sum).Sum
    $stats = [ordered]@{
        frames = $ms.Count
        seconds = Round3 ($sum / 1000)
        framesPerSecond = Round3 ($ms.Count * 1000 / $sum)
        p50Ms = Round3 (& $pick 0.5); p95Ms = Round3 (& $pick 0.95); p99Ms = Round3 (& $pick 0.99); maxMs = Round3 $ms[-1]
        over16Ms = @($ms | Where-Object { $_ -gt 16.7 }).Count
        over33Ms = @($ms | Where-Object { $_ -gt 33 }).Count
        over50Ms = @($ms | Where-Object { $_ -gt 50 }).Count
        over100Ms = @($ms | Where-Object { $_ -gt 100 }).Count
        collections = [int]($list | Measure-Object -Property gc -Sum).Sum
    }
    if ($null -ne $list[0].product) {
        $product = @($list | ForEach-Object { $_.product } | Sort-Object); $ui = @($list | ForEach-Object { $_.ui } | Sort-Object)
        $stats.productMsPerFrame = Round3 (($product | Measure-Object -Average).Average); $stats.productMaxMs = Round3 $product[-1]
        $stats.productShare = Round3 (($product | Measure-Object -Sum).Sum / $sum)
        $stats.uiMsPerFrame = Round3 (($ui | Measure-Object -Average).Average); $stats.uiMaxMs = Round3 $ui[-1]
    }
    $stats
}

$frequency = [double]$win.frequency
$status = if ($win.status -ceq 'complete' -and $cam.status -ceq 'ok') { 'complete' } else { 'incomplete' }
$timed = $Mode -ceq 'timed'
$frames = @()
$phases = [ordered]@{}; $buckets = @(); $slow = @(); $methods = @()
$flightFrom = $null; $flightFrames = [Collections.Generic.List[object]]::new(); $threadCounters = [ordered]@{}; $cut = ''
$measured = $win.measurement
if ($cam.startUtc -and @($win.frames).Count -ge 2) {
    $windowStart = [DateTime]::Parse($win.startUtc, $inv, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    $routeStart = [DateTime]::Parse($cam.startUtc, $inv, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    # Seconds from the window's start to the start of the flight.
    $flightFrom = ($routeStart - $windowStart).TotalSeconds + $LeadSeconds
    $frames = @($win.frames | Select-Object -Skip 1 | ForEach-Object {
        $withParts = $timed -and $_.Count -ge 6
        [pscustomobject]@{
            t = ([double]$_[0] - [double]$win.startTicks) / $frequency - $flightFrom
            frame = [long]$_[1]; ms = [double]$_[2] * 1000.0 / $frequency; gc = [int]$_[3]
            product = $(if ($withParts) { [double]$_[4] * 1000.0 / $frequency } else { $null })
            ui = $(if ($withParts) { [double]$_[5] * 1000.0 / $frequency } else { $null })
        }
    })
    if ($frames[-1].t -lt $flightSeconds) { $status = 'incomplete'; $cut = ', and the window ended before the flight did' }
    $half = $flightSeconds / 2
    $phases.lead = Stats @($frames | Where-Object { $_.t -lt 0 -and $_.t -ge (-$LeadSeconds) })
    $phases.flightFirstHalf = Stats @($frames | Where-Object { $_.t -ge 0 -and $_.t -lt $half })
    $phases.flightSecondHalf = Stats @($frames | Where-Object { $_.t -ge $half -and $_.t -lt $flightSeconds })
    $phases.flight = Stats @($frames | Where-Object { $_.t -ge 0 -and $_.t -lt $flightSeconds })
    if ($measured) {
        # One measured row per recorded frame, in the same order; the first recorded frame has no duration.
        $rows = @($measured.frames)
        $toMs = { param($ns) if ($null -eq $ns) { $null } else { [Math]::Round([double]$ns / 1e6, 4) } }
        for ($i = 0; $i -lt $frames.Count; $i++) {
            if ($frames[$i].t -lt 0 -or $frames[$i].t -ge $flightSeconds) { continue }
            $row = $rows[$i + 1]
            $flightFrames.Add(@([Math]::Round($frames[$i].ms, 4), (& $toMs $row[2]), (& $toMs $row[3]), (& $toMs $row[4])))
        }
        foreach ($column in 1..3) {
            $values = @($flightFrames | ForEach-Object { $_[$column] } | Where-Object { $null -ne $_ } | Sort-Object)
            $middle = if ($values.Count) { $values[[int][Math]::Ceiling(0.5 * $values.Count) - 1] } else { $null }
            # The game's own graphics overlay calls GPU time unreliable by this rule.
            $unreliable = $column -eq 3 -and $middle -gt 1.5 * $phases.flight.p50Ms
            if ($unreliable) { foreach ($row in $flightFrames) { $row[$column] = $null } }
            $threadCounters[('main', 'render', 'gpu')[$column - 1]] = if (!$values.Count) { 'missing' } elseif ($unreliable) { 'unreliable' } else { 'ok' }
        }
    }
    $phases.tail = Stats @($frames | Where-Object { $_.t -ge $flightSeconds })
    foreach ($group in $frames | Group-Object { [int][Math]::Floor($_.t) } | Sort-Object { [int]$_.Name }) {
        $s = Stats @($group.Group); $s.Insert(0, 'second', [int]$group.Name)
        if ($recorded) { $s.camera = Get-CameraWork ([int]$group.Name) }
        $buckets += $s
    }
    $callsByFrame = @{}
    if ($timed) { foreach ($c in @($win.calls)) { $key = [long]$c.frame; if (!$callsByFrame.ContainsKey($key)) { $callsByFrame[$key] = [Collections.Generic.List[object]]::new() }; $callsByFrame[$key].Add($c) } }
    foreach ($f in $frames | Sort-Object ms -Descending | Select-Object -First 20) {
        # A frame's time ends when its number starts: the work happened under the previous frame number.
        $inFrame = @()
        foreach ($number in ($f.frame - 1), $f.frame) {
            if ($callsByFrame.ContainsKey($number)) {
                $inFrame += @($callsByFrame[$number] | Where-Object { [double]$_.durationTicks * 1000.0 / $frequency -ge 0.5 } | Sort-Object { [double]$_.durationTicks } -Descending | Select-Object -First 12 |
                    ForEach-Object { [ordered]@{ frame = [long]$_.frame; method = ($_.method -replace '^RailroaderScenePatcher\.', ''); ms = Round3 ([double]$_.durationTicks * 1000.0 / $frequency) } })
            }
        }
        $slow += [ordered]@{ second = Round3 $f.t; frame = $f.frame; ms = Round3 $f.ms; productMs = Round3 $f.product; uiMs = Round3 $f.ui; collections = $f.gc; calls = $inFrame }
    }
    if ($timed -and $win.ContainsKey('methods')) {
        $secondOfFrame = @{}; foreach ($f in $frames) { $secondOfFrame[$f.frame] = $f.t }
        $methods = @($win.methods | Sort-Object { [double]$_.totalTicks } -Descending | Select-Object -First 40 | ForEach-Object {
            [ordered]@{
                method = ($_.method -replace '^RailroaderScenePatcher\.', ''); calls = [long]$_.calls
                totalMs = Round3 ([double]$_.totalTicks * 1000.0 / $frequency); maxMs = Round3 ([double]$_.maxTicks * 1000.0 / $frequency)
                maxSecond = $(if ($secondOfFrame.ContainsKey([long]$_.maxFrame)) { Round3 $secondOfFrame[[long]$_.maxFrame] } else { $null })
            }
        })
    }
} else { $status = 'incomplete' }

$id = [guid]::NewGuid().ToString('N')
$out = Join-Path $probeDir "FlightCheck-$id.json"
$result = [ordered]@{
    schemaVersion = 1; kind = 'flight-check'; status = $status; id = $id; phase = $Phase; utc = [DateTime]::UtcNow.ToString('o')
    run = $runDir; baseline = $isBaseline; product = $(if ($win.initialChallenge) { $win.initialChallenge.product } else { $null })
    parameters = [ordered]@{ routeCsv = (Resolve-Path -LiteralPath $RouteCsv).ProviderPath; routeSha256 = (Get-FileHash -LiteralPath $RouteCsv).Hash; mode = $Mode; drive = $Drive; recording = $recorded; frameLimit = $FrameLimit; counters = $Counters; leadSeconds = $LeadSeconds; tailSeconds = $TailSeconds; settleSeconds = $SettleSeconds; stillMeters = $StillMeters; windowSeconds = $windowSeconds }
    route = [ordered]@{ rows = $flight.Count; flightSeconds = Round3 $flightSeconds; meters = Round3 $meters; start = $startLine; result = $routeResultPath; status = $cam.status; error = $cam.error; startUtc = $cam.startUtc; endUtc = $cam.endUtc; durationSeconds = $cam.durationSeconds; frames = $cam.frames; maxErrorMeters = $cam.maxErrorMeters; meanErrorMeters = $cam.meanErrorMeters; maxErrorDegrees = $cam.maxErrorDegrees; maxErrorDistance = $cam.maxErrorDistance; maxPointerErrorPixels = $cam.maxPointerErrorPixels; end = $cam.line; adjusted = $cam.adjusted }
    window = [ordered]@{ result = $windowResultPath; status = $win.status; startUtc = $win.startUtc; flightStartsAtSecond = Round3 $flightFrom; frames = @($win.frames).Count; droppedFrames = $win.droppedFrames; omittedCallRecords = $win.omittedCallRecords; errors = $win.errors }
    measurement = $(if ($measured) { [ordered]@{ limitOff = $measured.limitOff; focused = $measured.focused; before = $measured.before; after = $measured.after; counters = $threadCounters; columns = @('frameMs', 'mainMs', 'renderMs', 'gpuMs'); flightFrames = $flightFrames } } else { $null })
    phases = $phases; seconds = $buckets; slowestFrames = $slow; methods = $methods
    identity = [ordered]@{ initial = $win.initialChallenge; final = $win.finalChallenge }
}
[IO.File]::WriteAllText($out, (($result | ConvertTo-Json -Depth 20).Replace("`r`n", "`n") + "`n"), [Text.UTF8Encoding]::new($false))

function F($v) { if ($null -eq $v) { '-' } else { ([double]$v).ToString('0.0', $inv) } }
'{0} {1}: {2} window, drive {3}; flight {4} s, {5} m, {6} route frames, max {7} m and mean {8} m from the route; ends at {9}' -f `
    $Phase, $status, $Mode, $Drive, (F $flightSeconds), (F $meters), $cam.frames, (F $cam.maxErrorMeters), (F $cam.meanErrorMeters), $cam.line
$exact = { param($Value) if ($null -eq $Value) { '-' } else { ([double]$Value).ToString('0.###', $inv) } }
'  largest deviation: position {0} m, angle {1} degrees, distance {2} m{3}' -f (& $exact $cam.maxErrorMeters), (& $exact $cam.maxErrorDegrees), (& $exact $cam.maxErrorDistance), $(if ($recorded) { ", pointer $(& $exact $cam.maxPointerErrorPixels) pixels" })
if ($measured) {
    '  frame limit off for the whole window: {0}; game had focus: {1}; counters: {2}' -f $measured.limitOff, $measured.focused, (@($threadCounters.Keys | ForEach-Object { "$_ $($threadCounters[$_])" }) -join ', ')
}
foreach ($name in $phases.Keys) {
    $s = $phases[$name]
    if (!$s.frames) { "  {0,-17} no frames" -f $name; continue }
    '  {0,-17} {1,5} frames, {2,6} fps, p50 {3,6} ms, p95 {4,6} ms, p99 {5,6} ms, max {6,7} ms, >33 ms {7,4}, >50 ms {8,4}, >100 ms {9,3}, collections {10,3}{11}' -f `
        $name, $s.frames, (F $s.framesPerSecond), (F $s.p50Ms), (F $s.p95Ms), (F $s.p99Ms), (F $s.maxMs), $s.over33Ms, $s.over50Ms, $s.over100Ms, $s.collections,
        $(if ($s.Contains('productMsPerFrame')) { ', product {0} ms a frame (max {1}, share {2:P0}), UI rebuild {3} ms a frame (max {4})' -f (F $s.productMsPerFrame), (F $s.productMaxMs), $s.productShare, (F $s.uiMsPerFrame), (F $s.uiMaxMs) } else { '' })
}
'  second  frames    p50    p95    max  >33  >50 >100   gc' + $(if ($timed) { '  product/frame  product max  UI/frame' } else { '' })
foreach ($s in $buckets) {
    '  {0,6}  {1,6} {2,6} {3,6} {4,6} {5,4} {6,4} {7,4} {8,4}{9}' -f $s.second, $s.frames, (F $s.p50Ms), (F $s.p95Ms), (F $s.maxMs), $s.over33Ms, $s.over50Ms, $s.over100Ms, $s.collections,
        $(if ($s.Contains('productMsPerFrame')) { '  {0,13}  {1,11}  {2,8}' -f (F $s.productMsPerFrame), (F $s.productMaxMs), (F $s.uiMsPerFrame) } else { '' })
}
if ($methods.Count) {
    '  timed methods by total time (first 15):'
    foreach ($m in $methods | Select-Object -First 15) { '    {0}: {1} calls, total {2} ms, max {3} ms at second {4}' -f $m.method, $m.calls, (F $m.totalMs), (F $m.maxMs), (F $m.maxSecond) }
}
$out
if ($status -cne 'complete') { throw "Flight check incomplete: window $($win.status) $(@($win.errors) -join ' | '), camera route $($cam.status) $($cam.error)$cut ($out)" }
