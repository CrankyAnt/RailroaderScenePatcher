#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the AudioCapture folder (audioCapture.requestDirectory).
#
#   Request-AudioCapture.ps1 -Start -Label crossing-east [-Seconds 10]
#   Request-AudioCapture.ps1 -Stop
# Prints the capture state and returns the WAV path when one is available.
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName = 'Start')][switch]$Start,
    [Parameter(Mandatory, ParameterSetName = 'Start')]
    [ValidatePattern('\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z', Options = [Text.RegularExpressions.RegexOptions]::None)]
    [string]$Label,
    [Parameter(ParameterSetName = 'Start')][ValidateRange(0.1, 3600.0)][double]$Seconds,
    [Parameter(Mandatory, ParameterSetName = 'Stop')][switch]$Stop,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
if (!$Start -and !$Stop) { throw 'Pass -Start or -Stop' }
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$currentPath = Join-Path $RunsRoot 'current.json'
if (!(Test-Path -LiteralPath $currentPath -PathType Leaf)) { throw 'No current GameTest run. Use GameTest.ps1 Run with -AudioCapture.' }
$current = Get-Content -LiteralPath $currentPath -Raw | ConvertFrom-Json -AsHashtable
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$deploy.ContainsKey('audioCapture') -or !$deploy.audioCapture.deployed) { throw 'The current run was started without -AudioCapture' }
$directory = $deploy.audioCapture.requestDirectory
if (!(Test-Path -LiteralPath $directory -PathType Container)) { throw "Audio capture request directory missing: $directory" }

$action = $PSCmdlet.ParameterSetName.ToLowerInvariant()
$id = [guid]::NewGuid().ToString('N')
$body = [ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('o', [Globalization.CultureInfo]::InvariantCulture); action = $action }
if ($action -ceq 'start') {
    $body.label = $Label
    if ($PSBoundParameters.ContainsKey('Seconds')) { $body.seconds = $Seconds }
}
$temp = Join-Path $directory "AudioCapture-$id.tmp"
$request = Join-Path $directory "AudioCapture-$id.request.json"
$result = Join-Path $directory "AudioCapture-$id.result.json"
[IO.File]::WriteAllText($temp, ($body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, $request)

$wait = [Diagnostics.Stopwatch]::StartNew()
while (!(Test-Path -LiteralPath $result -PathType Leaf)) {
    if ($wait.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw "No audio capture response within $TimeoutSeconds s. Check the Player log for '[GameTest AudioCapture]'. Result: $result" }
    Start-Sleep -Milliseconds 100
}
$response = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable
if ($response.schemaVersion -ne 1 -or $response.id -cne $id) { throw "Unexpected audio capture response schema or request ID ($result)" }
if ($response.status -cne 'ok') { throw "Audio capture request rejected: $($response.error) ($result)" }
Write-Verbose "Audio capture result: $result"
if ($response.state -ceq 'recording') {
    Write-Host 'Recording. The WAV will appear when capture stops.'
} elseif ($response.state -ceq 'stopped') {
    Write-Host 'Capture stopped.'
} else {
    throw "Unexpected audio capture state '$($response.state)' ($result)"
}
if ($response.wav) { [string]$response.wav }
