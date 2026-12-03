#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Summary of a crossing-bell audio capture written by PerformanceProbe (Request-Audio.ps1 prints it). Dot-source this file;
# it defines functions only.
#   Read-AudioSamples -Path <Audio-<id>.samples.jsonl>        rows in time order
#   Get-AudioSummary -Rows <rows> [-IntervalSeconds <s>]     playing intervals per source and controller SignalBell intervals
#   Format-AudioSummary -Summary <summary>                   short text lines
# A playing interval runs from the first sample where the source plays to the first later sample where it does not, or to the
# last sample of the capture. Each edge is therefore accurate to one sampling interval.
# The same interval arithmetic runs in Test-AudioSummary.ps1 on synthetic rows.

function Read-AudioSamples {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Samples file missing: $Path" }
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [IO.File]::ReadLines($Path)) { if ($line.Trim().Length) { $rows.Add(($line | ConvertFrom-Json)) } }
    return $rows.ToArray()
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

function Get-IntervalSeconds {
    param($Intervals)
    $total = 0.0
    foreach ($iv in @($Intervals)) { if ($null -ne $iv) { $total += ($iv.end - $iv.start) } }
    return $total
}

function Get-AudioSummary {
    [CmdletBinding()]
    param([object[]]$Rows = @(), [double]$IntervalSeconds = 0)
    $rows = @(@($Rows) | Where-Object { $null -ne $_ } | Sort-Object { [double]$_.t })
    $n = $rows.Count
    $times = [double[]]@($rows | ForEach-Object { [double]$_.t })

    $sourceInfo = [ordered]@{}
    foreach ($r in $rows) {
        foreach ($s in @($r.sources)) {
            $id = [string]$s.id
            if (-not $sourceInfo.Contains($id)) { $sourceInfo[$id] = [pscustomobject]@{ id = $s.id; path = [string]$s.path; series = [bool[]]::new($n) } }
        }
    }

    for ($i = 0; $i -lt $n; $i++) {
        foreach ($s in @($rows[$i].sources)) {
            if ($s.isPlaying -eq $true) { $sourceInfo[[string]$s.id].series[$i] = $true }
        }
    }

    $sources = @(foreach ($id in $sourceInfo.Keys) {
        $info = $sourceInfo[$id]
        $raw = @(Get-AudioIntervals -Times $times -Playing $info.series)
        [pscustomobject]@{
            id = $info.id
            path = $info.path
            intervals = $raw
            playingSeconds = Get-IntervalSeconds $raw
        }
    })

    $signal = [bool[]]::new($n)
    $keys = [System.Collections.Generic.List[string]]::new()
    for ($i = 0; $i -lt $n; $i++) {
        if ($rows[$i].signalBell -eq $true) { $signal[$i] = $true }
        if ($null -ne $rows[$i].keyBell -and -not $keys.Contains([string]$rows[$i].keyBell)) { $keys.Add([string]$rows[$i].keyBell) }
    }
    $signalIntervals = @(Get-AudioIntervals -Times $times -Playing $signal)

    return [pscustomobject]@{
        samples = $n
        firstSeconds = if ($n) { $times[0] } else { $null }
        lastSeconds = if ($n) { $times[$n - 1] } else { $null }
        intervalSeconds = $IntervalSeconds
        controller = [pscustomobject]@{ keyBell = @($keys); signalBell = $signalIntervals }
        sources = $sources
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
    foreach ($s in $Summary.sources) {
        $lines.Add("  source $($s.path) [id $($s.id)] playing $(Format-AudioSeconds $s.playingSeconds) s: $(Format-AudioIntervals $s.intervals)")
    }
    return $lines.ToArray()
}
