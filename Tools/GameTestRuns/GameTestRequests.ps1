#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Dot-source this file to talk to the helper mods in the running test game. A request is a file <Kind>-<id>.request.json
# in the folder of that helper; the helper takes the file away and writes <Kind>-<id>.result.json.

function Read-GameTestJson([string]$Path) { Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable -DateKind String }

# The current run: the content of its deploy.json, and runsRoot. An empty RunsRoot means the folder Runs in
# GAMETEST_DATAROOT, or else in C:\TMP\RailroaderGameTest.
function Get-GameTestRun([string]$RunsRoot) {
    if (!$RunsRoot) { $RunsRoot = Join-Path ($env:GAMETEST_DATAROOT ? $env:GAMETEST_DATAROOT : 'C:\TMP\RailroaderGameTest') 'Runs' }
    $current = Join-Path $RunsRoot 'current.json'
    if (!(Test-Path -LiteralPath $current -PathType Leaf)) { throw "No game test run in $RunsRoot" }
    $run = Read-GameTestJson (Join-Path (Read-GameTestJson $current).runDirectory 'deploy.json')
    $run.runsRoot = $RunsRoot
    $run
}

function Get-GameTestFolder($Run, [ValidateSet('PerformanceProbe', 'CameraHelper', 'AudioCapture', 'GamePilot')][string]$Helper) {
    $folder = switch ($Helper) {
        'PerformanceProbe' { $Run.probe.outputDirectory }
        'CameraHelper' { $Run.cameraHelper.requestDirectory }
        'AudioCapture' { $Run.audioCapture.requestDirectory }
        'GamePilot' { $Run.gamePilot.requestDirectory }
    }
    if (!$folder) { throw "The current run was started without $Helper" }
    $folder
}

function Assert-GameTestIdle([string]$Folder, [string]$Kind) {
    if (@(Get-ChildItem -LiteralPath $Folder -Filter "$Kind-*.request.json").Count) { throw "A $Kind request is already pending in $Folder" }
}

# Returns the id. -Alone refuses while another request of this kind waits. -Json adds members that are JSON text
# already, such as '"points":[...]'. -Name stop, with the id of an earlier request, ends that one.
function Send-GameTestRequest(
    [string]$Folder, [string]$Kind, [Collections.IDictionary]$Body, [switch]$Alone,
    [string]$Json, [string]$Id = [guid]::NewGuid().ToString('N'), [string]$Name = 'request'
) {
    if ($Alone) { Assert-GameTestIdle $Folder $Kind }
    $whole = [ordered]@{ schemaVersion = 1; id = $Id; issuedUtc = [DateTime]::UtcNow.ToString('o') }
    foreach ($key in $Body.Keys) { $whole[$key] = $Body[$key] }
    $text = $whole | ConvertTo-Json -Compress -Depth 10
    if ($Json) { $text = $text.Substring(0, $text.Length - 1) + ",$Json}" }
    $temp = Join-Path $Folder "$Kind-$Id.tmp"
    [IO.File]::WriteAllText($temp, $text, [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temp, (Join-Path $Folder "$Kind-$Id.$Name.json"))
    $Id
}

# Waits until the helper has taken the request, and withdraws it when that takes too long.
function Wait-GameTestPickup([string]$Folder, [string]$Kind, [string]$Id, [double]$Seconds) {
    $request = Join-Path $Folder "$Kind-$Id.request.json"
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    $game = Get-Process -Name Railroader -ErrorAction SilentlyContinue | Select-Object -First 1
    while (Test-Path -LiteralPath $request) {
        $problem = if (!$game -or $game.HasExited) { 'The game is not running' }
            elseif ([DateTime]::UtcNow -ge $until) { "The helper did not take the request within $Seconds s (world loaded? see the Player log)" }
        if ($problem) {
            Remove-Item -LiteralPath $request -ErrorAction SilentlyContinue
            throw "${problem}: $request"
        }
        Start-Sleep -Milliseconds 50
    }
}

# Returns path and value of the first of these files that is there. A file that is still being written doesn't parse yet.
function Wait-GameTestAnswer([string[]]$Path, [double]$Seconds, [string]$What = 'answer') {
    $game = Get-Process -Name Railroader -ErrorAction SilentlyContinue | Select-Object -First 1
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ($true) {
        $running = $game -and !$game.HasExited
        foreach ($file in $Path) {
            if (Test-Path -LiteralPath $file -PathType Leaf) { try { return [pscustomobject]@{ path = $file; value = Read-GameTestJson $file } } catch { } }
        }
        if (!$running) { throw "No ${What}: the game is not running ($($Path -join ', '))" }
        if ([DateTime]::UtcNow -ge $until) { throw "No $What within $Seconds s (world loaded? see the Player log): $($Path -join ', ')" }
        Start-Sleep -Milliseconds 100
    }
}

# Sends one request and returns path and value of the answer.
function Invoke-GameTestRequest([string]$Folder, [string]$Kind, [Collections.IDictionary]$Body, [double]$Seconds, [switch]$Alone) {
    $id = Send-GameTestRequest $Folder $Kind $Body -Alone:$Alone
    $answer = Wait-GameTestAnswer (Join-Path $Folder "$Kind-$id.result.json") $Seconds
    if ($answer.value.status -in 'rejected', 'error') { throw "$Kind request rejected: $($answer.value.error) ($($answer.path))" }
    $answer
}
