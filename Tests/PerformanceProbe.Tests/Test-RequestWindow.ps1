#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Offline check of how Request-Window.ps1 waits for the probe's result. Needs no game: a thread stands in for the probe
# in a synthetic data root (GAMETEST_DATAROOT).
#   pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-RequestWindow.ps1
$ErrorActionPreference = 'Stop'
$script:Failures = 0
function Check([bool]$Condition, [string]$Name, [string]$Detail = '') {
    if ($Condition) { "PASS $Name" } else { $script:Failures++; "FAIL $Name $Detail" }
}
$root = Join-Path ([IO.Path]::GetTempPath()) "RequestWindowTest-$([guid]::NewGuid().ToString('N'))"
$run = Join-Path $root 'Runs/run-1'; $out = Join-Path $run 'Probe'
New-Item -ItemType Directory -Path $out | Out-Null
[IO.File]::WriteAllText((Join-Path $root 'Runs/current.json'), (@{ runDirectory = $run } | ConvertTo-Json))
[IO.File]::WriteAllText((Join-Path $run 'deploy.json'), (@{ probe = @{ deployed = $true; outputDirectory = $out } } | ConvertTo-Json))
$script = Join-Path $PSScriptRoot '../../Tools/PerformanceProbe/Request-Window.ps1'
$previousRoot = $env:GAMETEST_DATAROOT
$env:GAMETEST_DATAROOT = $root
# The stand-in probe: picks the request up after pickupDelay seconds, writes the first half of the result after
# writeDelay more seconds and the rest a second later, as a large result is written. Without pickup it does nothing.
function Start-Probe([double]$PickupDelay, [double]$WriteDelay, [bool]$PickUp = $true) {
    Start-ThreadJob -ArgumentList $out, $PickupDelay, $WriteDelay, $PickUp -ScriptBlock {
        param($out, $pickupDelay, $writeDelay, $pickUp)
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        $request = $null
        while (!$request -and [DateTime]::UtcNow -lt $deadline) { $request = Get-ChildItem -LiteralPath $out -Filter 'Performance-*.request.json' | Select-Object -First 1; Start-Sleep -Milliseconds 50 }
        if (!$request -or !$pickUp) { return }
        Start-Sleep -Milliseconds ([int]($pickupDelay * 1000))
        $id = ($request.Name -replace '^Performance-', '' -replace '\.request\.json$', '')
        Remove-Item -LiteralPath $request.FullName
        Start-Sleep -Milliseconds ([int]($writeDelay * 1000))
        $body = [ordered]@{ schemaVersion = 1; status = 'complete'; frequency = 1000; frames = @(@(0, 0, 16), @(1, 1, 17), @(2, 2, 17)); calls = @(); omittedCallRecords = 0
            methods = @([ordered]@{ method = 'RailroaderScenePatcher.World.WorldSelectionOverlay.Draw'; calls = 3; totalTicks = 6; maxTicks = 3; threw = 0 }); initialChallenge = @{ missingOptionalTargets = @() } } | ConvertTo-Json -Depth 5 -Compress
        $half = [int]($body.Length / 2)
        $stream = [IO.FileStream]::new((Join-Path $out "Performance-$id.result.json"), [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes($body)
            $stream.Write($bytes, 0, $half); $stream.Flush()
            Start-Sleep -Seconds 1
            $stream.Write($bytes, $half, $bytes.Length - $half)
        } finally { $stream.Dispose() }
    }
}
function Invoke-Window([int]$Pickup, [int]$Margin) {
    try { $lines = @(& $script -Phase 'test' -Mode timed -DurationSeconds 1 -PickupSeconds $Pickup -MarginSeconds $Margin); return @{ Lines = $lines; Error = $null } }
    catch { return @{ Lines = @(); Error = $_.Exception.Message } }
}
try {
    # A window whose result arrives after the window plus its old fixed margin, measured from issue: picked up late,
    # written late and in two parts. It is waited for from pickup and read once complete.
    $job = Start-Probe -PickupDelay 2 -WriteDelay 3
    $r = Invoke-Window -Pickup 5 -Margin 4
    $job | Wait-Job | Remove-Job
    Check ($null -eq $r.Error -and ($r.Lines -join "`n") -match 'test timed 1s: 3 frames' -and ($r.Lines -join "`n") -match 'WorldSelectionOverlay.Draw: 3 calls') 'a late, slowly written result is waited for from pickup and read once complete' $r.Error
    # A request the probe never picks up is reported as such, and withdrawn so the next request is not blocked.
    $job = Start-Probe -PickupDelay 0 -WriteDelay 0 -PickUp $false
    $r = Invoke-Window -Pickup 2 -Margin 2
    $job | Wait-Job | Remove-Job
    Check ($r.Error -match 'did not pick the request up within 2 s' -and @(Get-ChildItem -LiteralPath $out -Filter 'Performance-*.request.json').Count -eq 0) 'a request that is not picked up is reported and withdrawn' $r.Error
    # A picked-up window without a result within its margin is reported with the time it waited after pickup.
    $job = Start-Probe -PickupDelay 0 -WriteDelay 6
    $r = Invoke-Window -Pickup 3 -Margin 1
    $job | Wait-Job | Remove-Job
    Check ($r.Error -match 'No result within 2 s after the probe picked the request up') 'a missing result is reported from pickup' $r.Error
} finally {
    $env:GAMETEST_DATAROOT = $previousRoot
    Get-Job | Remove-Job -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:Failures) { "$($script:Failures) FAILED"; exit 1 } else { 'ALL PASS' }
