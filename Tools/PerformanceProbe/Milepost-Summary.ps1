#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Summary of a track-marker registration snapshot (TrackMarker-<id>.result.json) and a milepost origin snapshot
# (MilePost-<id>.result.json) written by PerformanceProbe. Request-TrackMarker.ps1 and Request-MilePost.ps1 print these lines.
# Dot-source this file; it defines functions only. Results are read with ConvertFrom-Json -AsHashtable.
#   Get-TrackMarkerSummary -Result <result>     counts: registrations, alive and dead objects, sameAsSource, segment id mismatches
#   Format-TrackMarkerSummary -Summary <summary> short text lines, one line per registration
#   Get-MilePostSummary -Result <result>        cache state before and after, the described milepost, the Origin call
#   Format-MilePostSummary -Summary <summary>   short text lines
# A rejected or incomplete result is an error here; the request scripts report the probe's error instead.
# The same functions run in Test-MilepostSummary.ps1 on synthetic results.

# Numbers are formatted with the invariant culture, so the text does not change with the Windows decimal separator.
function Format-Number([double]$Value, [string]$Format) {
    return $Value.ToString($Format, [Globalization.CultureInfo]::InvariantCulture)
}

function Get-TrackMarkerSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Result)
    if ($Result['status'] -cne 'complete') { throw "track marker result is $($Result['status']): $($Result['error'])" }
    $rows = @($Result['registrations'])
    if ([int]$Result['registrationCount'] -ne $rows.Count) { throw "registrationCount $($Result['registrationCount']) differs from the $($rows.Count) registration rows" }
    $alive = @($rows | Where-Object { $_['objectAlive'] -eq $true }).Count
    $same = @($rows | Where-Object { $_['sameAsSource'] -eq $true }).Count
    $mismatch = @($rows | Where-Object { $_['segmentIdMatches'] -ne $true }).Count
    [ordered]@{
        markerId          = [string]$Result['markerId']
        source            = $Result['source']
        registrationCount = $rows.Count
        aliveCount        = $alive
        deadCount         = $rows.Count - $alive
        sameAsSourceCount = $same
        segmentIdMismatch = $mismatch
        exactlyOne        = ($rows.Count -eq 1)
        rows              = $rows
    }
}

function Format-TrackMarkerSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Summary)
    $verdict = if ($Summary.exactlyOne -and $Summary.aliveCount -eq 1) { 'exactly one registration, and its object is alive' }
               elseif ($Summary.registrationCount -eq 0) { 'no registration' }
               else { "$($Summary.registrationCount) registrations, $($Summary.aliveCount) with a live object (expected exactly one)" }
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("Track marker $($Summary.markerId): $($Summary.registrationCount) registration(s), $($Summary.aliveCount) alive, $($Summary.deadCount) dead")
    if ($Summary.source) { $lines.Add("  source $($Summary.source['scene']):$($Summary.source['path']) instance $($Summary.source['instanceId']) id $($Summary.source['id'])") }
    $lines.Add("  verdict: $verdict")
    if ($Summary.segmentIdMismatch) { $lines.Add("  segment id mismatches: $($Summary.segmentIdMismatch)") }
    foreach ($r in $Summary.rows) {
        $at = if ($r['objectPath']) { " at $($r['objectPath'])" } else { '' }
        $lines.Add(('  segment {0} end {1} distance {2} m, object {3} alive {4}{5}' -f $r['segmentId'], $r['end'], (Format-Number $r['distance'] 'F2'), $r['objectType'], $r['objectAlive'], $at))
    }
    return $lines.ToArray()
}

function Format-CacheEntry {
    param($Entry)
    switch ($Entry['state']) {
        'not cached' { return 'not cached' }
        'cached null' { return 'cached null (no origin found for this prefix)' }
        'cached' {
            if ($Entry['alive'] -ne $true) { return 'cached, but the cached object is destroyed' }
            return ('cached {0} (mileage {1}, origin {2}, instance {3})' -f $Entry['gameObjectPath'], (Format-Number $Entry['mileage'] 'F3'), $Entry['origin'], $Entry['instanceId'])
        }
        default { return "unknown state '$($Entry['state'])'" }
    }
}

function Get-MilePostSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Result)
    if ($Result['status'] -cne 'complete') { throw "milepost result is $($Result['status']): $($Result['error'])" }
    $call = $Result['originCall']
    [ordered]@{
        prefix       = [string]$Result['prefix']
        cache        = $Result['cache']
        milepost     = $Result['milepost']
        originCall   = $call
        cacheAfter   = $Result['cacheAfter']
        originCalled = [bool]($null -ne $call -and $call['invoked'] -eq $true)
    }
}

function Format-MilePostSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Summary)
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("MilePost prefix $($Summary.prefix): cache $(Format-CacheEntry $Summary.cache)")
    if ($Summary.milepost) { $m = $Summary.milepost; $lines.Add(('  milepost {0} prefix {1} origin {2} mileage {3}' -f $m['gameObjectPath'], $m['prefix'], $m['origin'], (Format-Number $m['mileage'] 'F3'))) }
    if ($Summary.originCalled) {
        $call = $Summary.originCall
        $res = if ($call['result']) { "returned $($call['result']['gameObjectPath'])" } else { 'returned no origin' }
        $err = if ($call['error']) { "; error $($call['error'])" } else { '' }
        $lines.Add("  Origin call: $res$err")
        if ($Summary.cacheAfter) { $lines.Add("  cache after the call: $(Format-CacheEntry $Summary.cacheAfter)") }
    }
    return $lines.ToArray()
}
