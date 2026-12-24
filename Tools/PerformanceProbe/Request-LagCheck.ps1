#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the probe and camera folders (probe.outputDirectory and cameraHelper.requestDirectory).
#
# Measures frame times while the camera pans 360 degrees in 36 steps, zooms to half its distance in eight steps,
# and returns to the start view in eight steps. The camera moves every 0.25 seconds by default.
#   Request-LagCheck.ps1 -Phase <name>
#   Request-LagCheck.ps1 -Phase <name> -ScreenshotScript <path> [-ShotsPerSecond 1] [-ShotScale 0.5]
# The capture script must accept -Label, -Folder, -Scale and -RunsRoot and write PNGs to the run's Screenshots folder.
# With a capture script, the default burst takes one shot per second at half size. -ShotsPerSecond 0 disables it.
# The probe folder holds LagCheck-<id>.json with frame times for the full window and for the camera path,
# camera timing, any captured screenshots, and the probe identity.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [ValidateRange(1, 720)][int]$Steps = 36,
    [ValidateRange(-1440, 1440)][double]$Degrees = 360,
    [ValidateRange(0.01, 100)][double]$ZoomFactor = 0.5,
    [ValidateRange(0, 100)][int]$ZoomSteps = 8,
    [ValidateRange(0.02, 5)][double]$StepSeconds = 0.25,
    [ValidateRange(0, 5)][int]$ShotsPerSecond = 1,
    [ValidateRange(0.1, 1.0)][double]$ShotScale = 0.5,
    [string]$ScreenshotScript,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture
if (!$PSBoundParameters.ContainsKey('ShotsPerSecond') -and
    !$PSBoundParameters.ContainsKey('ScreenshotScript') -and
    !$PSBoundParameters.ContainsKey('ShotScale')) {
    $ShotsPerSecond = 0
}
$pathSteps = $Steps + 2 * $ZoomSteps
$plannedSeconds = $pathSteps * $StepSeconds
$burstRequested = [int][Math]::Floor($plannedSeconds * $ShotsPerSecond)
if ($burstRequested -gt 0) {
    if (!$ScreenshotScript -or !(Test-Path -LiteralPath $ScreenshotScript -PathType Leaf)) {
        throw 'Pass -ScreenshotScript with the path to an existing PowerShell capture script that accepts -Label, -Folder, -Scale and -RunsRoot.'
    }
    $ScreenshotScript = (Resolve-Path -LiteralPath $ScreenshotScript).ProviderPath
}

. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$runDir = $current.runDirectory
$deploy = Get-Content -LiteralPath (Join-Path $runDir 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe or -Baseline' }
if (!$deploy.ContainsKey('cameraHelper') -or !$deploy.cameraHelper.deployed) { throw 'The current run was started without -CameraHelper; the lag check drives the camera through it' }
$probeDir = $deploy.probe.outputDirectory; $cameraDir = $deploy.cameraHelper.requestDirectory
$isBaseline = [bool]($deploy.ContainsKey('baseline') -and $deploy.baseline -and $deploy.baseline.enabled)

# The window opens before the path and closes after it: 1 s lead (the probe and the helper poll 4 times a second) and 1 s tail.
. (Join-Path $PSScriptRoot 'WindowSecondsLimit.ps1')
$windowSeconds = [int][Math]::Ceiling($plannedSeconds + 2)
if ($windowSeconds -gt $WindowSecondsLimit) { throw "The path takes $plannedSeconds s; with lead and tail the window would be $windowSeconds s, above the probe's $WindowSecondsLimit s limit. Use fewer steps or a shorter -StepSeconds." }
if (@(Get-ChildItem -LiteralPath $probeDir -Filter 'Performance-*.request.json').Count) { throw "A probe window request is already pending in $probeDir" }
if (@(Get-ChildItem -LiteralPath $cameraDir -Filter 'Camera-*.request.json').Count) { throw "A camera request is already pending in $cameraDir" }

function Read-Json([string]$Path) { Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable -DateKind String }
function Send([string]$Dir, [string]$Prefix, $Body) {
    $temp = Join-Path $Dir "$Prefix-$($Body.id).tmp"
    [IO.File]::WriteAllText($temp, ($Body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temp, (Join-Path $Dir "$Prefix-$($Body.id).request.json"))
}
function Wait-File([string]$Path, [double]$Seconds, [string]$What) {
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ([DateTime]::UtcNow -lt $until) { if (Test-Path -LiteralPath $Path -PathType Leaf) { try { return Read-Json $Path } catch { } }; Start-Sleep -Milliseconds 100 }
    throw "No $What within $Seconds s: $Path"
}

# 1. The camera must answer before anything is recorded.
$probeCamera = & (Join-Path $PSScriptRoot '../CameraHelper/Request-Camera.ps1') -Get -RunsRoot $RunsRoot
$startLine = @($probeCamera)[0]

# 2. Frames window; wait until the probe has taken the request (recording) or answered it (rejected).
$windowId = [guid]::NewGuid().ToString('N')
$windowResultPath = Join-Path $probeDir "Performance-$windowId.result.json"
Send $probeDir 'Performance' ([ordered]@{ schemaVersion = 1; id = $windowId; issuedUtc = [DateTime]::UtcNow.ToString('o'); phase = $Phase; mode = 'frames'; durationSeconds = $windowSeconds })
$until = [DateTime]::UtcNow.AddSeconds(5)
while ((Test-Path -LiteralPath (Join-Path $probeDir "Performance-$windowId.request.json")) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 50 }
if (Test-Path -LiteralPath (Join-Path $probeDir "Performance-$windowId.request.json")) { throw 'The probe did not take the window request within 5 s (world loaded? probe disabled? see the Player log)' }
if (Test-Path -LiteralPath $windowResultPath) { $w = Read-Json $windowResultPath; throw "Probe window rejected: $($w.error)" }
Start-Sleep -Milliseconds 750

# 3. Camera path, and the screenshot burst alongside it.
$pathId = [guid]::NewGuid().ToString('N')
$pathResultPath = Join-Path $cameraDir "Camera-$pathId.result.json"
Send $cameraDir 'Camera' ([ordered]@{ schemaVersion = 1; id = $pathId; issuedUtc = [DateTime]::UtcNow.ToString('o'); action = 'path'; rotateDegrees = $Degrees; rotateSteps = $Steps; zoomFactor = $ZoomFactor; zoomSteps = $ZoomSteps; stepSeconds = $StepSeconds })
$burstFolder = 'lag-' + $Phase + '-' + (Get-Date).ToString('HHmmss')
if ($burstFolder.Length -gt 64) { $burstFolder = $burstFolder.Substring(0, 64).TrimEnd('-') }
$burst = $null
if ($burstRequested -gt 0) {
    $burst = Start-ThreadJob -ArgumentList $ScreenshotScript, $burstFolder, $burstRequested, (1.0 / $ShotsPerSecond), $ShotScale, $RunsRoot -ScriptBlock {
        param($capture, $folder, $count, $interval, $scale, $runsRoot)
        $start = [Diagnostics.Stopwatch]::StartNew(); $taken = 0; $missed = 0
        for ($i = 1; $i -le $count; $i++) {
            $due = ($i - 1) * $interval
            $wait = $due - $start.Elapsed.TotalSeconds
            if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]($wait * 1000)) }
            elseif ($wait -lt -$interval) { $missed++; continue }   # more than one slot behind: skip, keep the schedule
            try { $null = & $capture -Label ('{0:D3}' -f $i) -Folder $folder -Scale $scale -RunsRoot $runsRoot; $taken++ } catch { $missed++ }
        }
        [pscustomobject]@{ taken = $taken; missed = $missed; seconds = $start.Elapsed.TotalSeconds }
    }
}

# 4. Results.
$cam = Wait-File $pathResultPath ($plannedSeconds + 15) 'camera path result'
$win = Wait-File $windowResultPath ($windowSeconds + 20) 'probe window result'
$shots = if ($burst) { $burst | Wait-Job -Timeout ([int]$plannedSeconds + 30) | Receive-Job; Remove-Job $burst -Force } else { $null }

function Stats([double[]]$ms, [double]$seconds) {
    $sorted = @($ms | Sort-Object)
    $pick = { param($q) if ($sorted.Count) { $sorted[[Math]::Max(0, [int][Math]::Ceiling($q * $sorted.Count) - 1)] } else { $null } }
    [ordered]@{
        seconds = [Math]::Round($seconds, 3)
        frames = $sorted.Count
        maxMs = $(if ($sorted.Count) { [Math]::Round($sorted[-1], 3) } else { $null })
        p50Ms = $(if ($sorted.Count) { [Math]::Round((& $pick 0.5), 3) } else { $null })
        p95Ms = $(if ($sorted.Count) { [Math]::Round((& $pick 0.95), 3) } else { $null })
        over33Ms = @($sorted | Where-Object { $_ -gt 33 }).Count
        over100Ms = @($sorted | Where-Object { $_ -gt 100 }).Count
    }
}
$frames = @($win.frames)
$frequency = [double]$win.frequency
$windowStats = $null; $pathStats = $null
if ($frames.Count -ge 2) {
    $deltas = @($frames | Select-Object -Skip 1 | ForEach-Object { [double]$_[2] * 1000.0 / $frequency })
    $windowStats = Stats $deltas ((([double]$frames[-1][0]) - [double]$frames[0][0]) / $frequency)
    # Frames that ended inside the camera path interval (window start and path start/end are both UTC).
    $windowStart = [DateTime]::Parse($win.startUtc, $inv, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    $pathFrom = ([DateTime]::Parse($cam.startUtc, $inv, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() - $windowStart).TotalSeconds
    $pathTo = ([DateTime]::Parse($cam.endUtc, $inv, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() - $windowStart).TotalSeconds
    $inPath = @($frames | Select-Object -Skip 1 | Where-Object { $t = ([double]$_[0] - [double]$win.startTicks) / $frequency; $t -ge $pathFrom -and $t -le $pathTo } | ForEach-Object { [double]$_[2] * 1000.0 / $frequency })
    $pathStats = Stats $inPath ($pathTo - $pathFrom)
}
$burstFiles = @(Get-ChildItem -LiteralPath (Join-Path $runDir "Screenshots\$burstFolder") -Filter '*.png' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object Name)
$status = if ($win.status -ceq 'complete' -and $cam.status -ceq 'ok' -and $windowStats) { 'complete' } else { 'incomplete' }
$id = [guid]::NewGuid().ToString('N')
$out = Join-Path $probeDir "LagCheck-$id.json"
$result = [ordered]@{
    schemaVersion = 1; kind = 'lag-check'; status = $status; id = $id; phase = $Phase; utc = [DateTime]::UtcNow.ToString('o')
    run = $runDir; baseline = $isBaseline; product = $(if ($win.initialChallenge) { $win.initialChallenge.product } else { $null })
    parameters = [ordered]@{ steps = $Steps; degrees = $Degrees; zoomFactor = $ZoomFactor; zoomSteps = $ZoomSteps; stepSeconds = $StepSeconds; shotsPerSecond = $ShotsPerSecond; shotScale = $ShotScale; windowSeconds = $windowSeconds; plannedPathSeconds = $plannedSeconds }
    startView = $startLine
    window = [ordered]@{ result = $windowResultPath; status = $win.status; startUtc = $win.startUtc; stats = $windowStats; droppedFrames = $win.droppedFrames; errors = $win.errors }
    path = [ordered]@{ result = $pathResultPath; status = $cam.status; startUtc = $cam.startUtc; endUtc = $cam.endUtc; durationSeconds = $cam.durationSeconds; applied = $cam.applied; skipped = $cam.skipped; maxLateMs = $cam.maxLateMs; meanLateMs = $cam.meanLateMs; error = $cam.error; stats = $pathStats }
    burst = [ordered]@{ folder = (Join-Path $runDir "Screenshots\$burstFolder"); requested = $burstRequested; taken = $(if ($shots) { $shots.taken } else { 0 }); missed = $(if ($shots) { $shots.missed } else { 0 }); files = $burstFiles }
    identity = [ordered]@{ initial = $win.initialChallenge; final = $win.finalChallenge }
}
[IO.File]::WriteAllText($out, (($result | ConvertTo-Json -Depth 20).Replace("`r`n", "`n") + "`n"), [Text.UTF8Encoding]::new($false))

function F($v) { if ($null -eq $v) { '-' } else { ([double]$v).ToString('0.0', $inv) } }
$s = $pathStats
'{0} {1}: path {2} s ({3}/{4} steps, {5} skipped, max late {6} ms); path frames {7}: max {8} ms, p50 {9} ms, p95 {10} ms, >33 ms {11}, >100 ms {12}; window {13} s, {14} frames, max {15} ms; burst {16} shots' -f `
    $Phase, $status, (F $cam.durationSeconds), $cam.applied, $cam.steps, $cam.skipped, (F $cam.maxLateMs), $s.frames, (F $s.maxMs), (F $s.p50Ms), (F $s.p95Ms), $s.over33Ms, $s.over100Ms, (F $windowStats.seconds), $windowStats.frames, (F $windowStats.maxMs), $burstFiles.Count
$out
if ($status -cne 'complete') { throw "Lag check incomplete: window $($win.status) $(@($win.errors) -join ' | '), camera path $($cam.status) $($cam.error) ($out)" }
