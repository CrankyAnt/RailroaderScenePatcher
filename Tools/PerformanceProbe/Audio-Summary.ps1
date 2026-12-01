#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Summary of a crossing-bell audio capture written by PerformanceProbe (Request-Audio.ps1 prints it). Dot-source this file;
# it defines functions only.
#   Read-AudioSamples -Path <Audio-<id>.samples.jsonl>        rows in time order
#   Get-AudioSummary -Rows <rows> [-IntervalSeconds <s>]     playing intervals per group and per source, the controller's
#                                                            SignalBell intervals, and per added bell its overlap with the native bell
#   Format-AudioSummary -Summary <summary>                   short text lines
# A playing interval runs from the first sample where the source plays to the first later sample where it does not, or to the
# last sample of the capture. Each edge is therefore accurate to one sampling interval.
# Groups: "native" holds every source that is not under an added-equipment wrapper; each wrapper path is one "added|<wrapper>"
# group. Membership is read per sample, so a source the game moves between parents counts under the parent it has at that sample.
# The same interval arithmetic runs in Test-AudioSummary.ps1 on synthetic rows.

function Read-AudioSamples {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Samples file missing: $Path" }
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [IO.File]::ReadLines($Path)) { if ($line.Trim().Length) { $rows.Add(($line | ConvertFrom-Json)) } }
    return $rows.ToArray()
}

function Get-AudioGroupKey {
    param($Source)
    if ($Source.wrapper) { return "added|$([string]$Source.wrapper)" }
    return 'native'
}

# Intervals of one boolean series over sample times; the open interval at the end closes at the last sample time.
function Get-AudioIntervals {
    param([double[]]$Times, [bool[]]$Playing)
    $out = [System.Collections.Generic.List[object]]::new()
    $open = $null
    for ($i = 0; $i -lt $Times.Count; $i++) {
        if ($Playing[$i]) { if ($null -eq $open) { $open = $Times[$i] } }
        elseif ($null -ne $open) { $out.Add([pscustomobject]@{ start = $open; end = $Times[$i] }); $open = $null }
    }
    if ($null -ne $open) { $out.Add([pscustomobject]@{ start = $open; end = $Times[$Times.Count - 1] }) }
    return $out.ToArray()
}

# Union of intervals: sorted by start, overlapping or touching intervals joined.
function Merge-AudioIntervals {
    param($Intervals)
    $list = @(@($Intervals) | Where-Object { $null -ne $_ } | Sort-Object start)
    $out = [System.Collections.Generic.List[object]]::new()
    foreach ($iv in $list) {
        if ($out.Count -gt 0 -and $iv.start -le ($out[$out.Count - 1].end + 1e-9)) {
            $last = $out[$out.Count - 1]
            if ($iv.end -gt $last.end) { $out[$out.Count - 1] = [pscustomobject]@{ start = $last.start; end = $iv.end } }
        }
        else { $out.Add([pscustomobject]@{ start = $iv.start; end = $iv.end }) }
    }
    return $out.ToArray()
}

function Get-IntervalSeconds {
    param($Intervals)
    $total = 0.0
    foreach ($iv in @($Intervals)) { if ($null -ne $iv) { $total += ($iv.end - $iv.start) } }
    return $total
}

function Get-OverlapSeconds {
    param($A, $B)
    $total = 0.0
    foreach ($a in @($A)) {
        if ($null -eq $a) { continue }
        foreach ($b in @($B)) {
            if ($null -eq $b) { continue }
            $overlap = [math]::Min($a.end, $b.end) - [math]::Max($a.start, $b.start)
            if ($overlap -gt 0) { $total += $overlap }
        }
    }
    return $total
}

function Get-AudioSummary {
    [CmdletBinding()]
    param([object[]]$Rows = @(), [double]$IntervalSeconds = 0)
    $rows = @(@($Rows) | Where-Object { $null -ne $_ } | Sort-Object { [double]$_.t })
    $n = $rows.Count
    $times = [double[]]@($rows | ForEach-Object { [double]$_.t })

    # Every source and every group that appears in any sample.
    $groupKeys = [System.Collections.Generic.List[string]]::new()
    $sourceInfo = [ordered]@{}
    foreach ($r in $rows) {
        foreach ($s in @($r.sources)) {
            $key = Get-AudioGroupKey $s
            if (-not $groupKeys.Contains($key)) { $groupKeys.Add($key) }
            $id = [string]$s.id
            if (-not $sourceInfo.Contains($id)) { $sourceInfo[$id] = [pscustomobject]@{ id = $s.id; path = [string]$s.path; wrappers = [System.Collections.Generic.List[string]]::new(); series = [bool[]]::new($n) } }
            if ($s.wrapper -and -not $sourceInfo[$id].wrappers.Contains([string]$s.wrapper)) { $sourceInfo[$id].wrappers.Add([string]$s.wrapper) }
        }
    }

    # Per-sample flags: a group or source plays at a sample when any of its members plays there.
    $groupSeries = [ordered]@{}
    foreach ($k in $groupKeys) { $groupSeries[$k] = [bool[]]::new($n) }
    for ($i = 0; $i -lt $n; $i++) {
        foreach ($s in @($rows[$i].sources)) {
            if ($s.isPlaying -ne $true) { continue }
            $groupSeries[(Get-AudioGroupKey $s)][$i] = $true
            $sourceInfo[[string]$s.id].series[$i] = $true
        }
    }

    $groups = @(foreach ($k in $groupKeys) {
        $raw = @(Get-AudioIntervals -Times $times -Playing $groupSeries[$k])
        [pscustomobject]@{
            key = $k
            kind = if ($k -eq 'native') { 'native' } else { 'added' }
            wrapper = if ($k -eq 'native') { $null } else { $k.Substring(6) }
            intervals = $raw
            playingSeconds = Get-IntervalSeconds $raw
        }
    })

    $sources = @(foreach ($id in $sourceInfo.Keys) {
        $info = $sourceInfo[$id]
        $raw = @(Get-AudioIntervals -Times $times -Playing $info.series)
        [pscustomobject]@{
            id = $info.id
            path = $info.path
            wrappers = @($info.wrappers)
            intervals = $raw
            playingSeconds = Get-IntervalSeconds $raw
        }
    })

    # Controller bell state per sample.
    $signal = [bool[]]::new($n)
    $keys = [System.Collections.Generic.List[string]]::new()
    for ($i = 0; $i -lt $n; $i++) {
        if ($rows[$i].signalBell -eq $true) { $signal[$i] = $true }
        if ($null -ne $rows[$i].keyBell -and -not $keys.Contains([string]$rows[$i].keyBell)) { $keys.Add([string]$rows[$i].keyBell) }
    }
    $signalIntervals = @(Get-AudioIntervals -Times $times -Playing $signal)

    # Each added bell against the native bell: total overlap and, per added passage, the best-overlapping native passage.
    $native = @(Merge-AudioIntervals -Intervals (@($groups | Where-Object { $_.kind -eq 'native' } | ForEach-Object { $_.intervals })))
    $addedBells = @(foreach ($g in @($groups | Where-Object { $_.kind -eq 'added' })) {
        $added = @(Merge-AudioIntervals -Intervals $g.intervals)
        $pairs = @(foreach ($a in $added) {
            $best = $null; $bestOverlap = 0.0
            foreach ($b in $native) {
                $overlap = [math]::Min($a.end, $b.end) - [math]::Max($a.start, $b.start)
                if ($overlap -gt $bestOverlap) { $best = $b; $bestOverlap = $overlap }
            }
            [pscustomobject]@{
                addedStart = $a.start
                addedEnd = $a.end
                nativeStart = if ($best) { $best.start } else { $null }
                nativeEnd = if ($best) { $best.end } else { $null }
                startOffset = if ($best) { $a.start - $best.start } else { $null }
                endOffset = if ($best) { $a.end - $best.end } else { $null }
            }
        })
        [pscustomobject]@{
            wrapper = $g.wrapper
            addedSeconds = Get-IntervalSeconds $added
            nativeSeconds = Get-IntervalSeconds $native
            overlapSeconds = Get-OverlapSeconds $added $native
            pairs = $pairs
        }
    })

    return [pscustomobject]@{
        samples = $n
        firstSeconds = if ($n) { $times[0] } else { $null }
        lastSeconds = if ($n) { $times[$n - 1] } else { $null }
        intervalSeconds = $IntervalSeconds
        controller = [pscustomobject]@{ keyBell = @($keys); signalBell = $signalIntervals }
        groups = $groups
        sources = $sources
        addedBells = $addedBells
    }
}

function Format-AudioSeconds {
    param([double]$Value)
    return $Value.ToString('0.000', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-AudioIntervals {
    param($Intervals)
    $list = @(@($Intervals) | Where-Object { $null -ne $_ })
    if ($list.Count -eq 0) { return 'none' }
    return (($list | ForEach-Object { '[{0}-{1}]' -f (Format-AudioSeconds $_.start), (Format-AudioSeconds $_.end) }) -join ' ')
}

function Format-AudioSummary {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Summary)
    $lines = [System.Collections.Generic.List[string]]::new()
    if ($Summary.samples -eq 0) { $lines.Add('samples: 0 (no sample was taken)'); return $lines.ToArray() }
    $lines.Add("samples: $($Summary.samples), from $(Format-AudioSeconds $Summary.firstSeconds) s to $(Format-AudioSeconds $Summary.lastSeconds) s, sampling interval $($Summary.intervalSeconds) s (each edge is accurate to one sample)")
    $lines.Add("controller SignalBell $(Format-AudioIntervals $Summary.controller.signalBell); keyBell: $(if (@($Summary.controller.keyBell).Count) { @($Summary.controller.keyBell) -join ', ' } else { 'none' })")
    foreach ($g in $Summary.groups) {
        $label = if ($g.kind -eq 'native') { 'native group (sources not under an added wrapper)' } else { "added bell $($g.wrapper)" }
        $lines.Add("  $label playing $(Format-AudioSeconds $g.playingSeconds) s: $(Format-AudioIntervals $g.intervals)")
    }
    foreach ($s in $Summary.sources) {
        $where = if (@($s.wrappers).Count) { "under $(@($s.wrappers) -join ', ')" } else { 'native' }
        $lines.Add("  source $($s.path) [id $($s.id), $where] playing $(Format-AudioSeconds $s.playingSeconds) s: $(Format-AudioIntervals $s.intervals)")
    }
    foreach ($b in $Summary.addedBells) {
        $lines.Add("overlap added $($b.wrapper) with native: $(Format-AudioSeconds $b.overlapSeconds) s of $(Format-AudioSeconds $b.addedSeconds) s added, native $(Format-AudioSeconds $b.nativeSeconds) s")
        $index = 0
        foreach ($p in @($b.pairs)) {
            $index++
            if ($null -eq $p.nativeStart) { $lines.Add("  passage ${index}: added [$(Format-AudioSeconds $p.addedStart)-$(Format-AudioSeconds $p.addedEnd)] has no overlapping native passage"); continue }
            $lines.Add("  passage ${index}: added [$(Format-AudioSeconds $p.addedStart)-$(Format-AudioSeconds $p.addedEnd)] native [$(Format-AudioSeconds $p.nativeStart)-$(Format-AudioSeconds $p.nativeEnd)]; start offset $(Format-AudioSeconds $p.startOffset) s, end offset $(Format-AudioSeconds $p.endOffset) s (added minus native)")
        }
    }
    return $lines.ToArray()
}
