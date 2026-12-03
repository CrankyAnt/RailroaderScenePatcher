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
function Src([int]$Id, [string]$Path, [bool]$Playing) {
    [ordered]@{ id = $Id; path = $Path; isPlaying = $Playing; time = 0.0; volume = 1.0; clip = 'uss-teardrop'; pos = @(0, 0, 0) }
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

# Scenario A: two bell sources play 0.2-0.6 and 0.3-0.7; controller SignalBell is on 0.2-0.6.
$rowsA = @(0..9 | ForEach-Object {
    $i = $_
    $first = $i -ge 2 -and $i -le 5
    $second = $i -ge 3 -and $i -le 6
    Row $i ($i -ge 2 -and $i -le 5) @(
        (Src 1 '/Crossing/Bell' $first),
        (Src 2 '/Crossing/Bell 2' $second)
    )
})
$a = Get-AudioSummary -Rows (Write-Rows 'A' $rowsA) -IntervalSeconds 0.1
Check ($a.samples -eq 10 -and (Near $a.firstSeconds 0) -and (Near $a.lastSeconds 0.9)) 'A: ten samples from 0 to 0.9 s'
Check ($a.controller.signalBell.Count -eq 1 -and (Near $a.controller.signalBell[0].start 0.2) -and (Near $a.controller.signalBell[0].end 0.6)) 'A: controller SignalBell is on 0.2-0.6 s'
$bellOne = $a.sources | Where-Object { $_.path -eq '/Crossing/Bell' }
$bellTwo = $a.sources | Where-Object { $_.path -eq '/Crossing/Bell 2' }
Check ($bellOne.intervals.Count -eq 1 -and (Near $bellOne.intervals[0].start 0.2) -and (Near $bellOne.intervals[0].end 0.6) -and (Near $bellOne.playingSeconds 0.4)) 'A: first source plays 0.2-0.6 s'
Check ($bellTwo.intervals.Count -eq 1 -and (Near $bellTwo.intervals[0].start 0.3) -and (Near $bellTwo.intervals[0].end 0.7) -and (Near $bellTwo.playingSeconds 0.4)) 'A: second source plays 0.3-0.7 s'
$text = Format-AudioSummary -Summary $a
Check (@($text | Where-Object { $_ -like '*source /Crossing/Bell*' }).Count -eq 2 -and @($text).Count -eq 4) 'A: summary text lists header, controller, and both sources'

# Scenario B: playing through the last sample ends the interval at the last sample time; a source missing from a
# sample counts as not playing there.
$rowsB = @(
    (Row 0 $false @((Src 9 '/Crossing/Bell' $true), (Src 8 '/Crossing/Other' $false))),
    (Row 1 $false @((Src 9 '/Crossing/Bell' $true))),
    (Row 2 $false @()),
    (Row 3 $false @((Src 9 '/Crossing/Bell' $true)))
)
$b = Get-AudioSummary -Rows (Write-Rows 'B' $rowsB) -IntervalSeconds 0.1
$bellNine = $b.sources | Where-Object { $_.id -eq 9 }
Check ($bellNine.intervals.Count -eq 2 -and (Near $bellNine.intervals[0].start 0) -and (Near $bellNine.intervals[0].end 0.2) -and (Near $bellNine.intervals[1].start 0.3) -and (Near $bellNine.intervals[1].end 0.3)) 'B: a gap sample splits the passage; an interval open at the end closes at the last sample'
Check (@($b.sources | Where-Object { $_.id -eq 8 })[0].playingSeconds -eq 0) 'B: a source that never plays has no intervals'

# Scenario C: no samples at all.
$c = Get-AudioSummary -Rows @() -IntervalSeconds 0.1
Check ($c.samples -eq 0 -and @($c.sources).Count -eq 0 -and @(Format-AudioSummary -Summary $c).Count -eq 1) 'C: an empty capture summarises without error'

# Scenario D: rows with an empty sources list and rows with one source are read and summarised.
$d = Write-Rows 'D' @((Row 0 $true @()), (Row 1 $true @((Src 1 '/Crossing/Bell' $true))))
Check ($d.Count -eq 2 -and @(Get-AudioSummary -Rows $d -IntervalSeconds 0.1).Count -eq 1) 'D: rows with and without sources are summarised'

if ($script:Failures) { "$($script:Failures) check(s) failed"; exit 1 }
'ALL PASS'
