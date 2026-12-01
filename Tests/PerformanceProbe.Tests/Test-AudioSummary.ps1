#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Offline check of the crossing-bell summary (Audio-Summary.ps1) on synthetic samples. Needs no game and no probe run.
#   pwsh -NoProfile -File Tests/PerformanceProbe.Tests/Test-AudioSummary.ps1
# Rows are written as JSON lines and read back through Read-AudioSamples, the same path Request-Audio.ps1 takes.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../Tools/PerformanceProbe/Audio-Summary.ps1')
$script:Failures = 0
function Check([bool]$Condition, [string]$Name) {
    if ($Condition) { "PASS $Name" } else { $script:Failures++; "FAIL $Name" }
}
function Near([double]$A, [double]$B) { [math]::Abs($A - $B) -lt 1e-9 }
$wrapper = '/Crossing/CrankyAnt Scene Patcher equipment bell-1'
$wrapperTwo = '/Crossing/CrankyAnt Scene Patcher equipment bell-2'
function Src([int]$Id, [string]$Path, [string]$Wrapper, [bool]$Playing) {
    [ordered]@{ id = $Id; path = $Path; wrapper = $Wrapper; isPlaying = $Playing; time = 0.0; volume = 1.0; clip = 'uss-teardrop'; pos = @(0, 0, 0) }
}
function Row([int]$Index, [bool]$Signal, [object[]]$Sources) {
    [ordered]@{ t = [math]::Round($Index / 10, 1); utc = '2026-11-17T00:00:00.0000000Z'; frame = 100 + $Index; signalBell = $Signal; keyBell = 'crossing-bell-key'; sources = @($Sources) }
}
function Write-Rows([string]$Name, $Rows) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) "AudioSummaryTest-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $dir | Out-Null
    try {
        $file = Join-Path $dir "$Name.samples.jsonl"
        [IO.File]::WriteAllLines($file, [string[]]@($Rows | ForEach-Object { $_ | ConvertTo-Json -Depth 6 -Compress }), [Text.UTF8Encoding]::new($false))
        return @(Read-AudioSamples -Path $file)
    } finally { Remove-Item -LiteralPath $dir -Recurse -Force }
}

# Scenario A: the native bell plays 0.2-0.6 and the added bell 0.3-0.7; the controller bell is on 0.2-0.6.
$rowsA = @(0..9 | ForEach-Object {
    $i = $_
    $native = $i -ge 2 -and $i -le 5
    $added = $i -ge 3 -and $i -le 6
    Row $i ($i -ge 2 -and $i -le 5) @(
        (Src 1 '/Crossing/Bell' $null $native),
        (Src 2 '/Crossing/CrankyAnt Scene Patcher equipment bell-1/Bell player' $wrapper $added)
    )
})
$a = Get-AudioSummary -Rows (Write-Rows 'A' $rowsA) -IntervalSeconds 0.1
$nativeGroup = $a.groups | Where-Object { $_.kind -eq 'native' }
$addedGroup = $a.groups | Where-Object { $_.wrapper -eq $wrapper }
Check ($a.samples -eq 10 -and (Near $a.firstSeconds 0) -and (Near $a.lastSeconds 0.9)) 'A: ten samples from 0 to 0.9 s'
Check ($nativeGroup.intervals.Count -eq 1 -and (Near $nativeGroup.intervals[0].start 0.2) -and (Near $nativeGroup.intervals[0].end 0.6)) 'A: native group plays 0.2-0.6 s'
Check ($addedGroup.intervals.Count -eq 1 -and (Near $addedGroup.intervals[0].start 0.3) -and (Near $addedGroup.intervals[0].end 0.7)) 'A: added bell plays 0.3-0.7 s'
Check ($a.controller.signalBell.Count -eq 1 -and (Near $a.controller.signalBell[0].start 0.2) -and (Near $a.controller.signalBell[0].end 0.6)) 'A: controller SignalBell is on 0.2-0.6 s'
$bell = $a.addedBells | Where-Object { $_.wrapper -eq $wrapper }
Check ((Near $bell.overlapSeconds 0.3) -and (Near $bell.addedSeconds 0.4) -and (Near $bell.nativeSeconds 0.4)) 'A: overlap of added and native bell is 0.3 s of 0.4 s each'
Check ($bell.pairs.Count -eq 1 -and (Near $bell.pairs[0].startOffset 0.1) -and (Near $bell.pairs[0].endOffset 0.1)) 'A: added bell starts 0.1 s after and stops 0.1 s after the native bell'
$sourceBell = $a.sources | Where-Object { $_.path -eq '/Crossing/Bell' }
Check ($sourceBell.intervals.Count -eq 1 -and (Near $sourceBell.playingSeconds 0.4) -and @($sourceBell.wrappers).Count -eq 0) 'A: per-source intervals of the native source'
$text = Format-AudioSummary -Summary $a
Check (@($text | Where-Object { $_ -like 'overlap added*' }).Count -eq 1 -and @($text).Count -ge 5) 'A: summary text names the overlap of each added bell'

# Scenario B: the game moves one source from the native bell to an added bell for samples 2-3. The source's own
# intervals stay whole, the native and added group intervals follow the parent at each sample, and touching
# passages (0.2 s end, 0.2 s start) do not count as overlap.
$rowsB = @(0..4 | ForEach-Object {
    $i = $_
    $under = if ($i -eq 1) { $null } elseif ($i -eq 2 -or $i -eq 3) { $wrapperTwo } else { $null }
    $playing = $i -ge 1 -and $i -le 3
    Row $i $false @((Src 5 '/Crossing/Pool/Source' $under $playing))
})
$b = Get-AudioSummary -Rows (Write-Rows 'B' $rowsB) -IntervalSeconds 0.1
$bNative = $b.groups | Where-Object { $_.kind -eq 'native' }
$bAdded = $b.groups | Where-Object { $_.wrapper -eq $wrapperTwo }
Check ($bNative.intervals.Count -eq 1 -and (Near $bNative.intervals[0].start 0.1) -and (Near $bNative.intervals[0].end 0.2)) 'B: native group follows the parent at each sample (0.1-0.2 s)'
Check ($bAdded.intervals.Count -eq 1 -and (Near $bAdded.intervals[0].start 0.2) -and (Near $bAdded.intervals[0].end 0.4)) 'B: added group follows the parent at each sample (0.2-0.4 s)'
$pool = $b.sources | Where-Object { $_.id -eq 5 }
Check ($pool.intervals.Count -eq 1 -and (Near $pool.intervals[0].start 0.1) -and (Near $pool.intervals[0].end 0.4) -and @($pool.wrappers).Count -eq 1) 'B: one source keeps one interval (0.1-0.4 s) across its parent change'
$bBell = $b.addedBells | Where-Object { $_.wrapper -eq $wrapperTwo }
Check ((Near $bBell.overlapSeconds 0) -and $bBell.pairs.Count -eq 1 -and $null -eq $bBell.pairs[0].nativeStart) 'B: touching passages are not an overlap and have no native pair'

# Scenario C: playing through the last sample ends the interval at the last sample time; a source missing from a
# sample counts as not playing there.
$rowsC = @(
    (Row 0 $false @((Src 9 '/Crossing/Bell' $null $true), (Src 8 '/Crossing/Other' $null $false))),
    (Row 1 $false @((Src 9 '/Crossing/Bell' $null $true))),
    (Row 2 $false @()),
    (Row 3 $false @((Src 9 '/Crossing/Bell' $null $true)))
)
$c = Get-AudioSummary -Rows (Write-Rows 'C' $rowsC) -IntervalSeconds 0.1
$cNative = $c.groups | Where-Object { $_.kind -eq 'native' }
Check ($cNative.intervals.Count -eq 2 -and (Near $cNative.intervals[0].start 0) -and (Near $cNative.intervals[0].end 0.2) -and (Near $cNative.intervals[1].start 0.3) -and (Near $cNative.intervals[1].end 0.3)) 'C: a gap sample splits the passage; an interval open at the end closes at the last sample'
Check (@($c.sources | Where-Object { $_.id -eq 8 })[0].playingSeconds -eq 0) 'C: a source that never plays has no intervals'

# Scenario D: no samples at all.
$d = Get-AudioSummary -Rows @() -IntervalSeconds 0.1
Check ($d.samples -eq 0 -and @($d.groups).Count -eq 0 -and @($d.addedBells).Count -eq 0 -and @(Format-AudioSummary -Summary $d).Count -eq 1) 'D: an empty capture summarises without error'

# Scenario E: rows with an empty sources list and rows with one source are read and summarised.
$e = Write-Rows 'E' @((Row 0 $true @()), (Row 1 $true @((Src 1 '/Crossing/Bell' $null $true))))
Check ($e.Count -eq 2 -and @(Get-AudioSummary -Rows $e -IntervalSeconds 0.1).Count -eq 1) 'E: rows with and without sources are summarised'

if ($script:Failures) { "$($script:Failures) check(s) failed"; exit 1 }
'ALL PASS'
