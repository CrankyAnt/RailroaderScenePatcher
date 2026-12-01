#Requires -Version 7.2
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
# Prints the summary and returns the result path. The result is Runs/<run>/probe/MilePost-<id>.result.json, which GameTest.ps1
# Collect copies with the rest of the Probe folder. Summary logic: Milepost-Summary.ps1 (checked by Test-MilepostSummary.ps1).
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]{1,32}$')][string]$Prefix,
    [ValidateNotNullOrEmpty()][string]$Scene,
    [ValidateNotNullOrEmpty()][string]$Path,
    [switch]$CallOrigin,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    # The GameTest Runs folder that holds current.json.
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
if (!$RunsRoot) {
    if (!$env:GAMETEST_DATAROOT) { throw 'Pass -RunsRoot or set GAMETEST_DATAROOT.' }
    $RunsRoot = Join-Path $env:GAMETEST_DATAROOT 'Runs'
}
. (Join-Path $PSScriptRoot 'Milepost-Summary.ps1')
if ([bool]$Scene -ne [bool]$Path) { throw 'Give -Scene and -Path together' }
if ($CallOrigin -and !$Scene) { throw "-CallOrigin needs -Scene and -Path of a MilePost with prefix $Prefix" }
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory
if (@(Get-ChildItem -LiteralPath $dir -Filter 'MilePost-*.request.json').Count) { throw "A milepost request is already pending in $dir" }

$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "MilePost-$id.tmp"
$result = Join-Path $dir "MilePost-$id.result.json"
$body = [ordered]@{
    schemaVersion = 1
    id            = $id
    issuedUtc     = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture)
    prefix        = $Prefix
    scene         = $(if ($Scene) { $Scene } else { $null })
    path          = $(if ($Path) { $Path } else { $null })
    callOrigin    = [bool]$CallOrigin
} | ConvertTo-Json -Depth 4 -Compress
[IO.File]::WriteAllText($temp, $body, [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "MilePost-$id.request.json"))

$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $result" }
if ($v['status'] -ceq 'rejected') { throw "Milepost request rejected: $($v['error']) ($result)" }

Format-MilePostSummary -Summary (Get-MilePostSummary -Result $v)
"result: $result"
