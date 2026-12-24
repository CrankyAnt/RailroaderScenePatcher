#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Compares the flights that Request-FlightCheck.ps1 -FrameLimit off recorded, over any number of game starts.
#   Flight-Summary.ps1 -Path <folder or FlightCheck-*.json>[, ...]
# The phase of a flight names its condition: a without the patcher, b with its window closed, c with its window open
# and Select in world on. Other phases, such as a warm-up, and timed flights don't count.
# Frame numbers of a condition cover the frames of all its flights together; counts are per flight. The spread is the
# largest difference between two flights of one condition. The spread of A is the noise that a difference may have.
# There is no verdict when the flights of a condition differ by more than -LimitMs or -LimitFrames, or when only the
# spread of the tested condition covers the difference, unless every flight fails.
# A refused flight is named and left out. Flights of different routes, drive modes or builds are not compared.
# The seconds list names where the average frame of C differs most from A, and what the camera did there.
param(
    [Parameter(Mandatory)][string[]]$Path,
    [ValidateRange(0, 100)][double]$LimitMs = 1,
    [ValidateRange(0, 1000)][int]$LimitFrames = 5,
    [ValidateRange(1, 1000)][double]$RouteMeters = 20,
    # The largest deviation of a recording, in metres and degrees.
    [ValidateRange(0, 100)][double]$RecordingDeviation = 0.5
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

function Rank($Values, [double]$Share) {
    $sorted = @($Values | Where-Object { $null -ne $_ } | Sort-Object)
    if ($sorted.Count) { [double]$sorted[[Math]::Max(0, [int][Math]::Ceiling($Share * $sorted.Count) - 1)] } else { $null }
}
function Measure-Flights($Flights) {
    $ms = @($Flights | ForEach-Object { $_.frames } | ForEach-Object { $_[0] })
    $counter = { param($column)
        foreach ($flight in $Flights) { if (!@($flight.frames | Where-Object { $null -ne $_[$column] }).Count) { return $null } }
        Rank @($Flights | ForEach-Object { $_.frames } | ForEach-Object { $_[$column] }) 0.5
    }
    [ordered]@{
        median = Rank $ms 0.5; p95 = Rank $ms 0.95; p99 = Rank $ms 0.99; longest = Rank $ms 1
        over16 = @($ms | Where-Object { $_ -gt 16.7 }).Count / $Flights.Count
        over33 = @($ms | Where-Object { $_ -gt 33 }).Count / $Flights.Count
        main = & $counter 1; render = & $counter 2; gpu = & $counter 3
        collections = ($Flights | Measure-Object -Property collections -Sum).Sum / $Flights.Count
    }
}

$files = @($Path | ForEach-Object { if (Test-Path -LiteralPath $_ -PathType Container) { Get-ChildItem -LiteralPath $_ -Filter 'FlightCheck-*.json' -Recurse } else { Get-Item -LiteralPath $_ } } | Sort-Object FullName -Unique)
$flights = @(); $refused = @()
foreach ($file in $files) {
    $v = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable -DateKind String
    if ($v.phase -cnotin 'a', 'b', 'c' -or $v.parameters.mode -cne 'frames') { continue }
    $m = $v.measurement
    $why = @(
        if ($v.status -cne 'complete') { 'the flight is incomplete' }
        if (!$m -or !$m.limitOff) { 'the frame limit was on' }
        if ($m -and !$m.focused) { 'the game lost focus' }
        $off = if ($v.parameters.recording) { $RecordingDeviation } else { $RouteMeters }
        $loose = $v.parameters.recording -and ($v.route.maxErrorDegrees -gt $off -or $v.route.maxErrorDistance -gt $off)
        if ($null -eq $v.route.maxErrorMeters -or $v.route.maxErrorMeters -gt $off -or $loose -or @($v.route.adjusted | Where-Object { $_ }).Count) {
            "it missed the route (up to $($v.route.maxErrorMeters) m, $($v.route.maxErrorDegrees) degrees and $($v.route.maxErrorDistance) m of distance off) $(@($v.route.adjusted) -join '; ')".Trim()
        }
        if ($v.product -cne $(if ($v.phase -ceq 'a') { 'absent' } else { 'present' })) { "the patcher was $($v.product) in the game" }
        if ($m -and !@($m.flightFrames).Count) { 'it has no frames' }
    )
    if ($why.Count) { $refused += "$($v.phase) $($v.utc) $($file.FullName): $($why -join ', ')"; continue }
    $same = [ordered]@{ route = $v.parameters.routeSha256; drive = $v.parameters.drive; commit = $v.identity.initial.sourceCommit }
    foreach ($binding in $v.identity.initial.runtimeBindings) { if (!$binding.absent -and $binding.assembly -cne 'PerformanceProbe') { $same[$binding.assembly] = $binding.sha256 } }
    $flights += [pscustomobject]@{ condition = $v.phase; run = $v.run; file = $file.FullName; same = $same; seconds = @($v.seconds | Where-Object { $_.second -ge 0 -and $_.second + 1 -le $v.route.flightSeconds }); frames = @($m.flightFrames); collections = $v.phases.flight.collections }
}
foreach ($line in $refused) { "REFUSED $line" }
$mixed = @(foreach ($name in $flights | ForEach-Object { $_.same.Keys } | Sort-Object -Unique) {
    $groups = @($flights | Where-Object { $_.same.Contains($name) } | Group-Object { $_.same[$name] })
    if ($groups.Count -gt 1) { foreach ($group in $groups) { "  $name $($group.Name): $($group.Group.file -join ', ')" } }
})
if ($mixed.Count) { 'NO VERDICT: these flights cannot be compared, because they differ in:'; $mixed; return }

$names = 'median', 'p95', 'p99', 'longest', 'over16', 'over33', 'main', 'render', 'gpu', 'collections'
function Show([string]$Label, $Values, [string]$Format) {
    $cells = foreach ($name in $names) { if ($null -eq $Values[$name]) { 'missing' } else { ([double]$Values[$name]).ToString($Format, $inv) } }
    '{0,-9}' -f $Label + (($cells | ForEach-Object { '{0,8}' -f $_ }) -join ' ')
}
function Get-PerName([scriptblock]$Value) { $result = [ordered]@{}; foreach ($name in $names) { $result[$name] = & $Value $name }; $result }

'Times in ms. >16.7, >33 and gc (garbage collections) are per flight; main, render and gpu are medians.'
'{0,-9}' -f '' + (('median', 'p95', 'p99', 'longest', '>16.7', '>33', 'main', 'render', 'gpu', 'gc' | ForEach-Object { '{0,8}' -f $_ }) -join ' ')
$all = @{}; $each = @{}; $spread = @{}
foreach ($condition in 'a', 'b', 'c') {
    $own = @($flights | Where-Object condition -CEQ $condition)
    if (!$own.Count) { continue }
    $label = $condition.ToUpperInvariant()
    $all[$condition] = Measure-Flights $own
    $each[$condition] = @($own | ForEach-Object { Measure-Flights @($_) })
    $spread[$condition] = Get-PerName { param($name)
        $values = @($each[$condition] | ForEach-Object { $_[$name] })
        if ($values -contains $null) { $null } else { $range = $values | Measure-Object -Minimum -Maximum; $range.Maximum - $range.Minimum }
    }
    Show $label $all[$condition] '0.00'
    for ($i = 0; $i -lt $own.Count; $i++) { Show "  $label $($i + 1)" $each[$condition][$i] '0.00' }
    Show '  spread' $spread[$condition] '0.00'
}
$differences = @{}
foreach ($pair in 'ca', 'ba', 'cb') {
    $to = $all["$($pair[0])"]; $from = $all["$($pair[1])"]
    if (!$to -or !$from) { continue }
    $differences[$pair] = Get-PerName { param($name) if ($null -eq $from[$name] -or $null -eq $to[$name]) { $null } else { $to[$name] - $from[$name] } }
    Show ('{0}-{1}' -f $pair[0], $pair[1]).ToUpperInvariant() $differences[$pair] '+0.00;-0.00;0.00'
}

if ($all.a -and $all.c) {
    function Get-SecondMeans([string]$Condition) {
        $means = @{}
        foreach ($group in $flights | Where-Object condition -CEQ $Condition | ForEach-Object { $_.seconds } | Group-Object { $_.second }) {
            $means[[int]$group.Name] = ($group.Group | ForEach-Object { 1000 / $_.framesPerSecond } | Measure-Object -Average).Average
        }
        $means
    }
    $inA = Get-SecondMeans 'a'; $inC = Get-SecondMeans 'c'
    'Seconds where the average frame of C differs most from A:'
    $camera = @{}; foreach ($s in $flights[0].seconds) { $camera[[int]$s.second] = $s.camera }
    foreach ($second in $inA.Keys | Where-Object { $inC.ContainsKey($_) } | Sort-Object { -[Math]::Abs($inC[$_] - $inA[$_]) }, { $_ } | Select-Object -First 5) {
        '  second {0,3}: {1} ms (A {2}, C {3}){4}' -f $second, ($inC[$second] - $inA[$second]).ToString('+0.00;-0.00;0.00', $inv), $inA[$second].ToString('0.00', $inv), $inC[$second].ToString('0.00', $inv), $(if ($camera[$second]) { ", $($camera[$second])" } else { '' })
    }
}

$short = @('a', 'b', 'c' | Where-Object { @($each[$_]).Count -lt 2 })
if ($short.Count) { "NO VERDICT: fewer than two usable flights of $(($short -join ', ').ToUpperInvariant())"; return }
$startsOfA = @($flights | Where-Object condition -CEQ 'a' | Select-Object -ExpandProperty run -Unique).Count
function Test-Difference([string]$Condition, [string]$Name, [string]$What, [double]$Judgeable, $FixedLimit) {
    $difference = $differences["${Condition}a"][$Name]
    $noise = $spread.a[$Name]; $own = $spread[$Condition][$Name]
    $limit = $FixedLimit ?? $noise
    $least = ($each[$Condition] | ForEach-Object { $_[$Name] } | Measure-Object -Minimum).Minimum - ($each.a | ForEach-Object { $_[$Name] } | Measure-Object -Maximum).Maximum
    $upper = $Condition.ToUpperInvariant()
    $unstable = @(if ($noise -gt $Judgeable) { 'A' }; if ($own -gt $Judgeable) { $upper })
    $verdict, $why = if ($least -gt $limit) { 'FAIL', '' }
    elseif ($unstable.Count) { 'NO VERDICT', "the flights of $($unstable -join ' and ') differ too much" }
    elseif ($null -eq $FixedLimit -and $difference -lt - [Math]::Max($noise, $own)) { 'NO VERDICT', "$upper is better than A by more than the noise, so the game starts differ" }
    elseif ($difference -le $limit) { 'PASS', '' }
    elseif ($null -eq $FixedLimit -and $difference -le $own) { 'NO VERDICT', "only the spread of $upper itself covers the difference" }
    else { 'FAIL', '' }
    if ($verdict -ceq 'FAIL') { $why = if ($startsOfA -lt 2) { 'fly A once more in a third start before you believe this' } else { "A comes from $startsOfA starts, no further start needed" } }
    '{0} {1}-A {2}: {3}, limit {4}{5}' -f $verdict, $upper, $What, $difference.ToString('+0.00;-0.00;0.00', $inv), $limit.ToString('0.00', $inv), $(if ($why) { " ($why)" } else { '' })
}
Test-Difference 'c' 'median' 'median ms' $LimitMs $LimitMs
Test-Difference 'c' 'p95' 'p95 ms' $LimitMs $LimitMs
Test-Difference 'c' 'over33' 'frames over 33 ms per flight' $LimitFrames $null
Test-Difference 'b' 'median' 'median ms' $LimitMs $null
Test-Difference 'b' 'p95' 'p95 ms' $LimitMs $null
Test-Difference 'b' 'over33' 'frames over 33 ms per flight' $LimitFrames $null
