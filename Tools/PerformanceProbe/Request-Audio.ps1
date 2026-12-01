#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Starts or stops a crossing-bell audio capture for the current GameTest run (probe runs only).
#   Request-Audio.ps1 -Start -Scene BushnellWhittier-MapManager -Path 'World/Large Scenery/Bryson/Grade Crossing - Bryson Everett' [-IntervalSeconds 0.1] [-MaxSeconds 180]
#       prints the capture id once the probe has resolved the controller (or throws with the probe's rejection).
#   Request-Audio.ps1 -Stop -Id <id>
#       ends the capture (unless it already ended at -MaxSeconds), prints the summary and the result path.
# The probe samples in Update every IntervalSeconds: every AudioSource at or below the controller (its path, wrapper, isPlaying,
# time, volume, clip and position), and the controller's SignalBell and KeyBell. Samples go to Runs/<run>/probe/Audio-<id>.samples.jsonl,
# the result to Audio-<id>.result.json and the summary to Audio-<id>.summary.json. GameTest.ps1 Collect copies the whole Probe folder.
# Summary logic: Audio-Summary.ps1 (checked by Test-AudioSummary.ps1).
[CmdletBinding(DefaultParameterSetName = 'Start')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Start')][switch]$Start,
    [Parameter(Mandatory, ParameterSetName = 'Start')][ValidateNotNullOrEmpty()][string]$Scene,
    [Parameter(Mandatory, ParameterSetName = 'Start')][ValidateNotNullOrEmpty()][string]$Path,
    [Parameter(ParameterSetName = 'Start')][ValidateRange(0.05, 1.0)][double]$IntervalSeconds = 0.1,
    [Parameter(ParameterSetName = 'Start')][ValidateRange(5, 600)][double]$MaxSeconds = 180,
    [Parameter(Mandatory, ParameterSetName = 'Stop')][switch]$Stop,
    [Parameter(Mandatory, ParameterSetName = 'Stop')][ValidatePattern('^[a-f0-9]{32}$')][string]$Id,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Audio-Summary.ps1')
if (!$RunsRoot) {
    if (!$env:GAMETEST_DATAROOT) { throw 'Pass -RunsRoot or set GAMETEST_DATAROOT.' }
    $RunsRoot = Join-Path $env:GAMETEST_DATAROOT 'Runs'
}
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory

function Send([string]$RequestId, [string]$Suffix, $Body) {
    $temp = Join-Path $dir "Audio-$RequestId.tmp"
    [IO.File]::WriteAllText($temp, ($Body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temp, (Join-Path $dir "Audio-$RequestId$Suffix"))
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
    if (@(Get-ChildItem -LiteralPath $dir -Filter 'Audio-*.request.json').Count) { throw "An audio request is already pending in $dir" }
    $Id = [guid]::NewGuid().ToString('N')
    Send $Id '.request.json' ([ordered]@{ schemaVersion = 1; id = $Id; issuedUtc = $utc; action = 'start'; scene = $Scene; path = $Path; intervalSeconds = $IntervalSeconds; maxSeconds = $MaxSeconds })
    $answer = Wait-Answer @((Join-Path $dir "Audio-$Id.started.json"), (Join-Path $dir "Audio-$Id.result.json"))
    if ($answer.value.status -cne 'capturing') { throw "Audio capture rejected: $($answer.value.error) ($($answer.path))" }
    "Capturing $Scene`:$Path every $IntervalSeconds s, at most $MaxSeconds s; controller $($answer.value.controllerPath); samples in $(Join-Path $dir $answer.value.samplesFile)"
    "Stop with: & '$PSCommandPath' -Stop -Id $Id"
    $Id
    return
}

$result = Join-Path $dir "Audio-$Id.result.json"
if (!(Test-Path -LiteralPath $result -PathType Leaf)) {
    Send $Id '.stop.json' ([ordered]@{ schemaVersion = 1; id = $Id; issuedUtc = $utc; action = 'stop' })
    $answer = Wait-Answer @($result, (Join-Path $dir "Audio-$Id.stop-rejected.json"))
    if ($answer.path -ne $result) { throw "Stop rejected: $($answer.value.error) ($($answer.path))" }
}
$v = (Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable)
if ($v.status -ceq 'rejected') { throw "Audio capture rejected: $($v.error) ($result)" }

$samples = Join-Path $dir $v.samplesFile
$rows = Read-AudioSamples -Path $samples
$summary = Get-AudioSummary -Rows $rows -IntervalSeconds ([double]$v.intervalSeconds)
$summaryPath = Join-Path $dir "Audio-$Id.summary.json"
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
"Audio capture $($v.status) ($($v.endReason)): $($v.samples) samples in $($v.scene):$($v.path)"
Format-AudioSummary -Summary $summary
"result: $result"
"samples: $samples"
"summary: $summaryPath"
if (@($v.errors).Count) { "errors: $(@($v.errors) -join ' | ')" }
if ($v.status -cne 'complete') { throw "Audio capture $($v.status): $(@($v.errors) -join ' | ') ($result)" }
