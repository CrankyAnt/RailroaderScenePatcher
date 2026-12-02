# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
#Requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameTestScript,
    [Parameter(Mandatory)][string]$GameTestDataRoot,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [Parameter(Mandatory)][string]$IdentityDatabase,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit,
    [string]$Worktree = (Join-Path $PSScriptRoot '../..')
)

$ErrorActionPreference = 'Stop'
$launcher = (Resolve-Path -LiteralPath $GameTestScript).ProviderPath
$camera = Join-Path $PSScriptRoot '../CameraHelper/Request-Camera.ps1'
$worktree = (Resolve-Path -LiteralPath $Worktree).ProviderPath
$build = (Resolve-Path -LiteralPath $BuildDirectory).ProviderPath
$database = (Resolve-Path -LiteralPath $IdentityDatabase).ProviderPath
$GameTestDataRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($GameTestDataRoot)
$runsRoot = Join-Path $GameTestDataRoot 'Runs'
$export = Join-Path $PSScriptRoot 'Export-SceneIdentity.py'
$mapId = 'crankyant/fixed-placement-fixture-map'
$pairId = [guid]::NewGuid().ToString('N').Substring(0, 8)

# Waits for the operator. With SCENEFACTS_SIGNALS set to a local folder, a session that cannot answer a console prompt
# writes <name>.go there instead of pressing Enter; the wait ends after two hours.
function Wait-Operator([string]$Prompt, [string]$Name) {
    if (!$env:SCENEFACTS_SIGNALS) { $null = Read-Host $Prompt; return }
    $signal = Join-Path $env:SCENEFACTS_SIGNALS "$Name.go"
    Remove-Item -LiteralPath $signal -ErrorAction SilentlyContinue
    Write-Host "$Prompt (signal file: $signal)"
    $wait = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $signal -PathType Leaf)) {
        if ($wait.Elapsed.TotalHours -ge 2) { throw "No signal $signal within two hours." }
        Start-Sleep -Milliseconds 500
    }
    Remove-Item -LiteralPath $signal
}

function Read-Json([string]$Path) {
    Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
}

function Assert-DumpHash([string]$Path, [string]$Hash) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ine $Hash) {
        throw "SHA-256 mismatch in $Path"
    }
}

function Read-CameraReply([string]$Path) {
    $reply = Read-Json $Path
    if ($reply.status -cne 'ok' -or $reply.camera -cne 'Strategy' -or $reply.followCar) {
        throw "Expected a stationary Strategy camera. See $Path"
    }
    $reply
}

function Set-DumpView([string]$View) {
    if (!$View) {
        $initialPath = & $camera -RunsRoot $runsRoot -Get -TimeoutSeconds 30 | Select-Object -Last 1
        $View = (Read-CameraReply $initialPath).line
    }
    $replyPath = & $camera -RunsRoot $runsRoot -View $View -TimeoutSeconds 30 | Select-Object -Last 1
    $reply = Read-CameraReply $replyPath
    foreach ($key in 'x', 'y', 'z', 'yaw', 'pitch', 'distance') {
        if ($null -eq $reply.view.$key -or $null -eq $reply.requested.$key) {
            throw "Camera reply lacks $key. See $replyPath"
        }
        $difference = [Math]::Abs($reply.view.$key - $reply.requested.$key)
        if ($key -eq 'yaw') {
            $difference %= 360
            $difference = [Math]::Min($difference, 360 - $difference)
        }
        if ($difference -gt 0.1) { throw "Camera reply changed $key. See $replyPath" }
    }
    Write-Host $reply.line
}

function Stop-DumpSession([string]$Reason) {
    $errorRecord = [InvalidOperationException]::new($Reason)
    $errorRecord.Data['StopSceneFactsSession'] = $true
    throw $errorRecord
}

function Get-DumpResult([string]$Label) {
    $request = Join-Path $requests "$Label.request"
    $resultPath = Join-Path $output "$Label.result.json"
    $writeFailure = Join-Path $requests "$Label.result-write-failed.json"
    $failurePrefix = "[SceneFactsDump] RESULT_WRITE_FAILED ${Label}: "
    Write-Host "Capturing $Label. Leave the camera alone."
    $logFile = [IO.File]::Open($log, 'Open', 'Read', [IO.FileShare]::ReadWrite)
    try {
        $logFile.Position = $logFile.Length
        $reader = [IO.StreamReader]::new($logFile)
        $logTail = ''
        New-Item -ItemType File -Path $request | Out-Null
        $submitted = $true
        $wait = [Diagnostics.Stopwatch]::StartNew()
        while ($true) {
            if (Test-Path -LiteralPath $writeFailure -PathType Leaf) {
                Stop-DumpSession "SceneFactsDump could not write the result for $Label. See $writeFailure and $log"
            }
            $logTail += $reader.ReadToEnd()
            if ($logTail.Contains($failurePrefix)) {
                Stop-DumpSession "SceneFactsDump could not write the result for $Label. See $log"
            }
            if ($logTail.Length -ge $failurePrefix.Length) {
                $logTail = $logTail.Substring($logTail.Length - $failurePrefix.Length + 1)
            }
            if (Test-Path -LiteralPath $resultPath -PathType Leaf) { break }
            if (!(Get-Process -Id $deploy.launch.pid -ErrorAction SilentlyContinue)) {
                Stop-DumpSession "Railroader exited before publishing the result for $Label. See $log"
            }
            if ($wait.Elapsed.TotalSeconds -ge 750) {
                Stop-DumpSession "No result for $Label after 750 seconds. Its completion is unknown. See $log"
            }
            Start-Sleep -Milliseconds 500
        }
    } catch {
        if ($submitted -and !$_.Exception.Data['StopSceneFactsSession']) {
            Stop-DumpSession "Could not confirm completion for $Label. $($_.Exception.Message) See $log"
        }
        throw
    } finally {
        if ($reader) { $reader.Dispose() } else { $logFile.Dispose() }
    }

    $result = Read-Json $resultPath
    if ($result.label -cne $Label) { throw "Unexpected label in $resultPath" }
    if ($result.status -cne 'success') { throw "$($result.reason) See $resultPath" }
    $leaf = [string]$result.snapshotDirectory
    if ($leaf -cnotmatch '^[A-Za-z0-9_-]+$') { throw "Invalid snapshot directory in $resultPath" }
    $folder = Join-Path $output $leaf
    $manifestPath = Join-Path $folder 'manifest.json'
    Assert-DumpHash $manifestPath $result.manifestSha256
    $manifest = Read-Json $manifestPath
    if ($manifest.status -cne 'complete' -or $manifest.label -cne $Label -or
        $manifest.mapId -cne $mapId -or $manifest.mode -cne $manifestMode) {
        throw "Unexpected status, label, map, or mode in $manifestPath"
    }
    Assert-DumpHash (Join-Path $folder 'facts.jsonl.gz') $manifest.factsSha256
    $planPath = Join-Path $folder 'camera-plan.json'
    Assert-DumpHash $planPath $manifest.cameraPlanSha256
    Write-Host "$Label complete in $($manifest.durationSeconds) s. See $manifestPath"
    [pscustomobject]@{ Manifest = $manifest; PlanPath = $planPath }
}

function Get-CameraSites([string]$PlanPath) {
    $sites = @((Read-Json $PlanPath).sites | Where-Object { $null -ne $_ })
    if (!$sites.Count) { throw "No survey sites in $PlanPath" }
    for ($i = 0; $i -lt $sites.Count; $i++) {
        if ($sites[$i].label -cne ('site-{0:00}' -f ($i + 1)) -or
            $sites[$i].view -cnotmatch ' distance=40$') {
            throw "Invalid 40 m survey site at position $($i + 1) in $PlanPath"
        }
    }
    $sites
}

function Get-Dump([string]$Label, [string]$View) {
    foreach ($attempt in $Label, "$Label-retry-1") {
        try {
            Set-DumpView $View
            $capture = Get-DumpResult $attempt
            if ($Label -ceq 'survey') { $null = Get-CameraSites $capture.PlanPath }
            return $capture
        } catch {
            $reason = $_.Exception.Message
            $stopSession = $_.Exception.Data['StopSceneFactsSession']
            Write-Warning "$attempt failed. $reason"
            $failure = @{ label = $attempt; reason = $reason } | ConvertTo-Json -Compress
            try { Add-Content -LiteralPath $failureLog -Value $failure }
            catch { Write-Warning "Could not record the failure in $failureLog. $($_.Exception.Message)" }
            if ($stopSession) { throw }
        }
    }
    Write-Warning "$Label failed after two attempts."
}

function Invoke-SceneFactsRun([string]$Mode, [string]$SavedPlan) {
    $manifestMode = if ($Mode -ceq 'MapEditor') { 'Editor' } else { 'Standard' }
    & $launcher Run -DataRoot $GameTestDataRoot -Baseline -Worktree $worktree -Commit $commit `
        -Fixture FixedPlacementBaseline -EnableFixture -CameraHelper -SceneFactsDump $build -SceneFactsMode $Mode |
        Out-Host
    $current = Read-Json (Join-Path $runsRoot 'current.json')
    $deploy = Read-Json (Join-Path $current.runDirectory 'deploy.json')
    $name = "scene-facts-$($Mode.ToLowerInvariant())-$pairId"
    try {
        if (!$deploy.launch.verified -or !$deploy.sceneFactsDump.deployed -or
            $deploy.sceneFactsDump.mode -cne $Mode -or $current.commit -cne $commit) {
            throw "The current GameTest run does not match $Mode on $commit."
        }
        $requests = $deploy.sceneFactsDump.requestDirectory
        $output = $deploy.sceneFactsDump.outputDirectory
        $log = $deploy.launch.log
        $failureLog = Join-Path $current.runDirectory 'procedure-failures.jsonl'
        Write-Host "Player log $log"
        Write-Host "Requests $requests"
        Write-Host "Output $output"

        $previousCache = $env:PYTHONPYCACHEPREFIX
        try {
            $env:PYTHONPYCACHEPREFIX = Join-Path $env:TEMP 'repo-pycache'
            py -3.13 $export $database (Join-Path $output 'scene-identity.jsonl') | Out-Host
            if ($LASTEXITCODE -ne 0) { throw 'Scene identity export failed.' }
        } finally {
            $env:PYTHONPYCACHEPREFIX = $previousCache
        }
        Wait-Operator "Press Enter after Issue39 fixed placement has opened in $Mode and the Strategy camera is ready" "ready-$Mode"
        if ($Mode -ceq 'MapEditor') {
            $survey = Get-Dump 'survey'
            if (!$survey) { Stop-DumpSession 'The Map Editor survey failed twice. The Sandbox run needs its camera plan.' }
            $SavedPlan = Join-Path $current.runDirectory 'editor-camera-plan.json'
            [IO.File]::Copy($survey.PlanPath, $SavedPlan, $false)
            Write-Host "Saved editor camera plan to $SavedPlan"
        }
        $sites = @(Get-CameraSites $SavedPlan)
        $near = Get-Dump $sites[0].label $sites[0].view
        $wide = Get-Dump 'site-01-wide' ($sites[0].view -creplace ' distance=40$', ' distance=500')
        $failed = !$near -or !$wide
        if ($near -and $wide -and ($near.Manifest.worldId -cne $wide.Manifest.worldId -or
            $near.Manifest.comparisonReliable -ne $true -or $wide.Manifest.comparisonReliable -ne $true)) {
            Write-Warning "$Mode distance comparison is unreliable. See the first site's manifests."
        }
        for ($i = 1; $i -lt $sites.Count; $i++) {
            if (!(Get-Dump $sites[$i].label $sites[$i].view)) { $failed = $true }
        }
    } finally {
        while (Get-Process -Id $deploy.launch.pid -ErrorAction SilentlyContinue) {
            Wait-Operator 'Quit Railroader without saving, then press Enter to collect this run' "quit-$Mode"
        }
        try { & $launcher Collect -DataRoot $GameTestDataRoot -Name $name | Out-Host }
        catch {
            $collectFailed = $true
            Write-Warning "Collect failed. $($_.Exception.Message)"
        }
    }
    [pscustomobject]@{ PlanPath = $SavedPlan; Failed = ($failed -or $collectFailed) }
}

foreach ($file in $launcher, $camera, $database, $export, (Join-Path $build 'SceneFactsDump.dll'), (Join-Path $build 'Info.json')) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required file is missing at $file" }
}
$launcherParameters = (Get-Command $launcher).Parameters
if (!$launcherParameters.ContainsKey('SceneFactsDump') -or !$launcherParameters.ContainsKey('SceneFactsMode')) {
    throw 'This procedure requires a GameTest launcher with SceneFactsDump and SceneFactsMode support.'
}
if (!(Get-Command py -ErrorAction SilentlyContinue)) {
    throw 'Install Python 3.13 with the py launcher before running this procedure.'
}
$editor = Invoke-SceneFactsRun 'MapEditor'
$sandbox = Invoke-SceneFactsRun 'Sandbox' $editor.PlanPath
if ($editor.Failed -or $sandbox.Failed) {
    $evidence = Join-Path $GameTestDataRoot 'Evidence'
    throw "The paired run had unresolved capture or Collect failures. See the warnings and $evidence."
}
