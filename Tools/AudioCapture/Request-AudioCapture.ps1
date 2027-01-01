#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Starts or stops a recording of the game's sound in the current game test run.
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
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$directory = Get-GameTestFolder (Get-GameTestRun $RunsRoot) AudioCapture

$body = [ordered]@{ action = $PSCmdlet.ParameterSetName.ToLowerInvariant() }
if ($Start) {
    $body.label = $Label
    if ($PSBoundParameters.ContainsKey('Seconds')) { $body.seconds = $Seconds }
}
$answer = Invoke-GameTestRequest $directory AudioCapture $body $TimeoutSeconds
$response = $answer.value; $result = $answer.path
Write-Verbose "Audio capture result: $result"
if ($response.state -ceq 'recording') {
    Write-Host 'Recording. The WAV will appear when capture stops.'
} elseif ($response.state -ceq 'stopped') {
    Write-Host 'Capture stopped.'
} else {
    throw "Unexpected audio capture state '$($response.state)' ($result)"
}
if ($response.wav) { [string]$response.wav }
