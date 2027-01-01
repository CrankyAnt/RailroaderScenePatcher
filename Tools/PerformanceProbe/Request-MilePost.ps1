#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Requests one read-only snapshot of Helpers.MilePost's origin cache for the current GameTest run (started with -Probe).
# The cache is the static _originMilePosts dictionary, keyed by prefix. It reports "not cached", "cached null" (the origin lookup
# found none) or the cached origin's scene path and mileage, with alive false when that object was destroyed.
#   Request-MilePost.ps1 -Prefix T
#       the cache entry for prefix T
#   Request-MilePost.ps1 -Prefix T -Scene <scene> -Path '<hierarchy/path>'
#       also describes that MilePost (its prefix must be T)
#   Request-MilePost.ps1 -Prefix T -Scene <scene> -Path '<hierarchy/path>' -CallOrigin
#       also calls that MilePost's Origin getter, which the game itself calls, and reports the result and the cache afterwards.
#       This is the only request that changes the probe's view of the game, and it changes only the cache entry for T.
# Prints the summary and returns the path to MilePost-<id>.result.json in the probe folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]{1,32}$')][string]$Prefix,
    [ValidateNotNullOrEmpty()][string]$Scene,
    [ValidateNotNullOrEmpty()][string]$Path,
    [switch]$CallOrigin,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) PerformanceProbe
. (Join-Path $PSScriptRoot 'Milepost-Summary.ps1')
if ([bool]$Scene -ne [bool]$Path) { throw 'Give -Scene and -Path together' }
if ($CallOrigin -and !$Scene) { throw "-CallOrigin needs -Scene and -Path of a MilePost with prefix $Prefix" }

$answer = Invoke-GameTestRequest $dir MilePost ([ordered]@{
    prefix = $Prefix; scene = $Scene ? $Scene : $null; path = $Path ? $Path : $null; callOrigin = [bool]$CallOrigin
}) $TimeoutSeconds -Alone
$v = $answer.value; $result = $answer.path

Format-MilePostSummary -Summary (Get-MilePostSummary -Result $v)
"result: $result"
