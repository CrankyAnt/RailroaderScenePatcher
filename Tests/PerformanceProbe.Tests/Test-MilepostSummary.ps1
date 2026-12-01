#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Offline check of the track-marker and milepost summaries (Milepost-Summary.ps1) on synthetic probe results. Needs no game.
#   pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-MilepostSummary.ps1
# Results are written as JSON in the probe's shape and read back with ConvertFrom-Json -AsHashtable, as the request scripts do.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../Tools/PerformanceProbe/Milepost-Summary.ps1')
$script:Failures = 0
function Check([bool]$Condition, [string]$Name) {
    if ($Condition) { "PASS $Name" } else { $script:Failures++; "FAIL $Name" }
}
function Parse([string]$Json) { $Json | ConvertFrom-Json -AsHashtable -DateKind String }
function Reg([string]$Segment, [string]$End, [double]$Distance, [bool]$Alive, [bool]$Match = $true) {
    $row = [ordered]@{ segmentId = $Segment; id = 'Mdow'; end = $End; distance = $Distance; intValue = 1; objectType = 'Track.TrackMarker'
        objectAlive = $Alive; objectInstanceId = 4242; segmentIdMatches = $Match }
    if ($Alive) { $row['objectPath'] = 'World/Markers/Mdow' }
    $row
}
function Track([object[]]$Rows, [int]$Count = -1, [string]$Status = 'complete') {
    $n = if ($Count -lt 0) { $Rows.Count } else { $Count }
    Parse ([ordered]@{ schemaVersion = 1; status = $Status; markerId = 'Mdow'; registrationCount = $n; registrations = @($Rows)
        source = $null; error = 'probe said no' } | ConvertTo-Json -Depth 6 -Compress)
}
function Cache([hashtable]$Entry) { Parse ([ordered]@{ schemaVersion = 1; status = 'complete'; prefix = 'T'; cache = $Entry; milepost = $null; originCall = $null; cacheAfter = $null } | ConvertTo-Json -Depth 6 -Compress) }

# Track markers: scenario A, one registration with a live object.
$a = Track @((Reg 'seg-12' 'A' 3.5 $true))
$sa = Get-TrackMarkerSummary -Result $a
Check ($sa.registrationCount -eq 1 -and $sa.aliveCount -eq 1 -and $sa.deadCount -eq 0 -and $sa.exactlyOne) 'A: one live registration is exactly one'
$fa = Format-TrackMarkerSummary -Summary $sa
Check (($fa -join "`n") -match 'exactly one registration, and its object is alive') 'A: verdict names exactly one live registration'
Check (($fa -join "`n") -match 'segment seg-12 end A distance 3\.50 m') 'A: row shows segment, end and distance'

# Scenario B: two registrations in two segments, one with a destroyed object (stale after a reload).
$b = Track @((Reg 'seg-12' 'A' 3.5 $true), (Reg 'seg-40' 'B' 110.25 $false))
$sb = Get-TrackMarkerSummary -Result $b
Check ($sb.registrationCount -eq 2 -and $sb.aliveCount -eq 1 -and $sb.deadCount -eq 1 -and -not $sb.exactlyOne) 'B: two registrations with one dead are not exactly one'
Check (((Format-TrackMarkerSummary -Summary $sb) -join "`n") -match '2 registrations, 1 with a live object \(expected exactly one\)') 'B: verdict counts both registrations'
Check (((Format-TrackMarkerSummary -Summary $sb) -join "`n") -match 'object TrackMarker alive False|object Track\.TrackMarker alive False') 'B: dead row is shown as alive False'

# Scenario C: no registration at all.
$c = Track @()
$sc = Get-TrackMarkerSummary -Result $c
Check ($sc.registrationCount -eq 0 -and -not $sc.exactlyOne) 'C: zero registrations'
Check (((Format-TrackMarkerSummary -Summary $sc) -join "`n") -match 'verdict: no registration') 'C: verdict says no registration'

# Scenario D: scene mode with sameAsSource and a segment id mismatch.
$d = Parse ([ordered]@{ schemaVersion = 1; status = 'complete'; markerId = 'Mdow'; registrationCount = 1
    source = [ordered]@{ scene = 'Scene'; path = 'World/Markers/Mdow'; gameObjectPath = 'World/Markers/Mdow'; instanceId = 4242; id = 'Mdow' }
    registrations = @((Reg 'seg-12' 'A' 0.0 $true $false)) } | ConvertTo-Json -Depth 6 -Compress)
$sd = Get-TrackMarkerSummary -Result $d
Check ($sd.segmentIdMismatch -eq 1 -and $sd.registrationCount -eq 1) 'D: a segment id mismatch is counted'
Check (((Format-TrackMarkerSummary -Summary $sd) -join "`n") -match 'source Scene:World/Markers/Mdow instance 4242 id Mdow') 'D: scene-mode source line is shown'

# Scenario E: the count disagrees with the rows, and a rejected result, both throw.
$threw = $false; try { Get-TrackMarkerSummary -Result (Track @((Reg 'seg-12' 'A' 1.0 $true)) -Count 2) | Out-Null } catch { $threw = $true }
Check $threw 'E: registrationCount that differs from the rows is refused'
$threw = $false; try { Get-TrackMarkerSummary -Result (Track @() -Status 'rejected') | Out-Null } catch { $threw = $true }
Check $threw 'E: a rejected result is refused'

# MilePost scenario F: nothing cached for the prefix.
$f = Cache @{ state = 'not cached' }
$sf = Get-MilePostSummary -Result $f
Check (@(Format-MilePostSummary -Summary $sf)[0] -eq 'MilePost prefix T: cache not cached') 'F: not cached is reported'
Check (-not $sf.originCalled) 'F: no Origin call without a request'

# Scenario G: a cached origin that is alive, and an Origin call that returned it.
$origin = [ordered]@{ state = 'cached'; alive = $true; instanceId = 77; gameObjectPath = 'World/Mileposts/T-0'; prefix = 'T'; origin = $true; mileage = 0.0 }
$g = Parse ([ordered]@{ schemaVersion = 1; status = 'complete'; prefix = 'T'; cache = $origin
    milepost = [ordered]@{ instanceId = 78; gameObjectPath = 'World/Mileposts/T-3'; prefix = 'T'; origin = $false; mileage = 3.5 }
    originCall = [ordered]@{ invoked = $true; result = $origin }
    cacheAfter = $origin } | ConvertTo-Json -Depth 6 -Compress)
$sg = Get-MilePostSummary -Result $g
$lg = Format-MilePostSummary -Summary $sg
Check ($sg.originCalled -and ($lg -join "`n") -match 'cache cached World/Mileposts/T-0 \(mileage 0\.000, origin True, instance 77\)') 'G: alive cache entry is described'
Check (($lg -join "`n") -match 'milepost World/Mileposts/T-3 prefix T origin False mileage 3\.500') 'G: described milepost is shown'
Check (($lg -join "`n") -match 'Origin call: returned World/Mileposts/T-0') 'G: Origin call result is shown'

# Scenario H: cached null, a destroyed cached object, and an Origin call that threw.
$sh = Get-MilePostSummary -Result (Cache @{ state = 'cached null' })
Check (@(Format-MilePostSummary -Summary $sh)[0] -match 'cached null \(no origin found') 'H: cached null is reported'
$sh2 = Get-MilePostSummary -Result (Cache @{ state = 'cached'; alive = $false })
Check (@(Format-MilePostSummary -Summary $sh2)[0] -match 'destroyed') 'H: destroyed cached object is reported'
$h = Parse ([ordered]@{ schemaVersion = 1; status = 'complete'; prefix = 'T'; cache = @{ state = 'not cached' }
    originCall = [ordered]@{ invoked = $true; result = $null; error = 'InvalidOperationException: boom' }; cacheAfter = @{ state = 'cached null' } } | ConvertTo-Json -Depth 6 -Compress)
$lh = Format-MilePostSummary -Summary (Get-MilePostSummary -Result $h)
Check (($lh -join "`n") -match 'Origin call: returned no origin; error InvalidOperationException: boom') 'H: an Origin error is shown'
Check (($lh -join "`n") -match 'cache after the call: cached null') 'H: cache after the call is shown'

# Scenario I: a rejected milepost result is refused.
$threw = $false; try { Get-MilePostSummary -Result (Parse ([ordered]@{ status = 'rejected'; error = 'x' } | ConvertTo-Json -Compress)) | Out-Null } catch { $threw = $true }
Check $threw 'I: a rejected milepost result is refused'

if ($script:Failures) { "$($script:Failures) check(s) failed"; exit 1 }
'ALL PASS'
