#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the PerformanceProbe folder (probe.outputDirectory).
#
# Requests one read-only PerformanceProbe UI style capture for the current GameTest run.
#   Request-UiStyle.ps1 -Phase <name> -Root '<hierarchy/path prefix>' [-Summary]
# -Root selects the object at that full hierarchy path (from the scene root, for example
# 'WindowManager/Canvas - Modals/Game.MapEditor.MapEditorWindow') and everything below it; 'A/B' does not match 'A/BC'.
# Only active RectTransforms under active, enabled root canvases are captured. Per node: screen rectangle in pixels
# (bottom-left origin, xMin,yMin,xMax,yMax), size in canvas units, owning canvas; per text the text (first 80 characters),
# font asset, size, RGBA, inherited alpha, style and alignment; per image the sprite, type and tint; per layout group the
# spacing and padding; per layout element its sizes; per selectable interactable, IsInteractable(), transition, colors,
# current selection state and Toggle.isOn. Also the screen size and every root canvas with its scale factor and its
# first-level children, so a prefix that matches nothing shows the paths on offer. The probe never modifies UI.
# The console lists nodes that carry a graphic, layout or selectable component (-Summary: counts only); the result JSON
# holds every node in the probe folder.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [Parameter(Mandatory)][ValidateScript({ $_ -and -not ($_.Split('/') -contains '') })][string]$Root,
    [switch]$Summary,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory
if (@(Get-ChildItem -LiteralPath $dir -Filter 'UiStyle-*.request.json').Count) { throw "A UI style request is already pending in $dir" }

$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "UiStyle-$id.tmp"
$result = Join-Path $dir "UiStyle-$id.result.json"
$body = [ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('o'); phase = $Phase; root = $Root } | ConvertTo-Json -Compress
[IO.File]::WriteAllText($temp, $body, [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "UiStyle-$id.request.json"))
$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $result" }
if ($v.status -ceq 'rejected') { throw "UI style request rejected: $($v.error) ($result)" }

$inv = [Globalization.CultureInfo]::InvariantCulture
function Num($x) { if ($null -eq $x) { 'null' } else { ([double]$x).ToString('0.#########', $inv) } }
function List($a) { if ($null -eq $a) { 'null' } else { '({0})' -f ((@($a) | ForEach-Object { Num $_ }) -join ', ') } }
function Quote($s) { "'" + ($s -replace "`r", '\r' -replace "`n", '\n') + "'" }
function Short($t) { if ($null -eq $t) { $null } else { $t.Split('.')[-1] } }

'{0} {1} frame {2}: {3} nodes, {4} inactive skipped, status {5}' -f $Phase, $v.root, $v.frame, $v.nodeCount, $v.inactiveSkipped, $v.status
'screen {0} x {1}, dpi {2}' -f $v.screen.width, $v.screen.height, (Num $v.screen.dpi)
foreach ($c in @($v.rootCanvases)) {
    '  canvas {0}: {1}, scale {2}, sorting {3}{4}' -f $c.path, $c.renderMode, (Num $c.scaleFactor), $c.sortingOrder, $(if ($c.worldCamera) { ", camera $($c.worldCamera)" } else { '' })
    if ($v.nodeCount -eq 0) { foreach ($k in @($c.children)) { '    child {0}{1}' -f $k.name, $(if ($k.activeInHierarchy) { '' } else { ' [inactive]' }) } }
}
if (!$Summary) {
    foreach ($n in @($v.nodes)) {
        $lines = [Collections.Generic.List[string]]::new()
        foreach ($g in @($n.graphics)) {
            $alpha = if ($null -eq $g.inheritedAlpha) { '' } else { " inherited alpha $(Num $g.inheritedAlpha)" }
            if ($g.ContainsKey('error')) { $lines.Add("    $(Short $g.component) ERROR $($g.error)") }
            elseif ($g.ContainsKey('font')) { $lines.Add(('    text {0} {1} {2} rgba {3}{4} {5} {6}{7}' -f (Quote $g.text), $g.font, (Num $g.fontSize), (List $g.color), $alpha, $g.alignment, $g.fontStyle, $(if ($g.autoSize) { ' autosize' } else { '' }))) }
            elseif ($g.ContainsKey('sprite')) { $lines.Add(('    image {0} {1} tint {2}{3}' -f $g.sprite, $g.imageType, (List $g.color), $alpha)) }
            else { $lines.Add(('    graphic {0} rgba {1}{2}' -f (Short $g.component), (List $g.color), $alpha)) }
        }
        foreach ($l in @($n.layoutGroups)) {
            if ($l.ContainsKey('error')) { $lines.Add("    $(Short $l.component) ERROR $($l.error)"); continue }
            $lines.Add(('    layout {0} spacing {1} padding l,r,t,b {2} {3}' -f (Short $l.component), $(if ($l.spacing -is [Collections.IList]) { List $l.spacing } else { Num $l.spacing }), (List $l.padding), $l.childAlignment))
        }
        foreach ($e in @($n.layoutElements)) { if ($e.ContainsKey('error')) { $lines.Add("    LayoutElement ERROR $($e.error)") } else { $lines.Add(('    element min {0} preferred {1} flexible {2}{3}' -f (List $e.min), (List $e.preferred), (List $e.flexible), $(if ($e.ignoreLayout) { ' ignoreLayout' } else { '' }))) } }
        foreach ($s in @($n.selectables)) {
            if ($s.ContainsKey('error')) { $lines.Add("    $(Short $s.component) ERROR $($s.error)"); continue }
            $lines.Add(('    selectable {0} interactable {1} IsInteractable {2} state {3} transition {4}{5}' -f (Short $s.component), $s.interactable, $s.isInteractable, $s.selectionState, $s.transition, $(if ($s.ContainsKey('isOn')) { " isOn $($s.isOn)" } else { '' })))
        }
        if ($lines.Count -eq 0) { continue }
        $rel = if ($n.path -ceq $v.root) { '.' } else { $n.path.Substring($v.root.Length + 1) }
        '{0}  rect {1} size {2}' -f $rel, (List $n.screenRect), (List $n.size)
        $lines
    }
}
$result
if ($v.status -cne 'complete') { throw "UI style capture $($v.status): $(@($v.errors) -join ' | ') ($result)" }
