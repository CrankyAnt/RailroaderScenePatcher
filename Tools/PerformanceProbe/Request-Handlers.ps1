#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the PerformanceProbe folder (probe.outputDirectory).
#
# Requests one read-only PerformanceProbe event-handler snapshot.
#   Request-Handlers.ps1 -Phase load-1 [-Set world|editor|gizmo|all]
#   Request-Handlers.ps1 -Phase load-1 -TargetsFile <targets.json>
# The default set is all. -TargetsFile takes a JSON array of 1 to 32 targets.
# A target needs the fields listed for its kind. Each target can include a label.
#   static    type, path and member (for example Game.Diagnostics.MessageCollector, Shared, OnMessageAdded)
#   objects   type and member (all live scene instances of the type)
#   scene     scene, path, component and member (one component on an object at a full hierarchy path)
#   eventBus  type (the full name of the subscribed message type)
# For static and objects, path is a dot-separated chain of field or property names. For objects, path and
# pathContains are optional. The static, objects and scene kinds accept field to name a separate backing field.
# Presets (member names checked against Railroader 0.6.2 build 26335745):
#   world  : Map.Runtime.MapManager._instance OnTileBuilt (the current instance, read from the field so the Instance
#            getter's lookup does not run), every live MapManager's OnTileBuilt, MessageCollector.Shared
#            OnMessageAdded and OnMessageUpdated
#   editor : MapEditorController.Shared.MapEditor.UndoManager DidChange, and the patcher panel's native window
#            (RailroaderScenePatcher.UI.Window.ScenePatchWindow.NativeWindow) OnShownDidChange and OnDidResize
#   gizmo  : EventBus subscribers of Game.Events.WorldDidMoveEvent
# Patcher handlers are those whose method is in RailroaderScenePatcher or RailroaderScenePatcher.* (such as .Core).
# A target whose source is absent (for example the editor targets outside the map editor) reports an error line and the
# snapshot status is incomplete. The probe still reads the other targets. The script prints one line per
# source and returns the path to the result JSON in the probe folder.
[CmdletBinding(DefaultParameterSetName = 'Set')]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$Phase,
    [Parameter(ParameterSetName = 'Set')][ValidateSet('world', 'editor', 'gizmo', 'all')][string]$Set = 'all',
    [Parameter(Mandatory, ParameterSetName = 'File')][string]$TargetsFile,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json
if (!$deploy.probe.deployed) { throw 'The current run was started without -Probe' }
$dir = $deploy.probe.outputDirectory

function Target([string]$Label, [hashtable]$Fields) { $t = [ordered]@{ label = $Label }; foreach ($k in $Fields.Keys | Sort-Object) { $t[$k] = $Fields[$k] }; $t }
$presets = [ordered]@{
    world = @(
        (Target 'MapManager current OnTileBuilt' @{ kind = 'static'; type = 'Map.Runtime.MapManager'; path = '_instance'; member = 'OnTileBuilt' }),
        (Target 'MapManager instances OnTileBuilt' @{ kind = 'objects'; type = 'Map.Runtime.MapManager'; member = 'OnTileBuilt' }),
        (Target 'MessageCollector OnMessageAdded' @{ kind = 'static'; type = 'Game.Diagnostics.MessageCollector'; path = 'Shared'; member = 'OnMessageAdded' }),
        (Target 'MessageCollector OnMessageUpdated' @{ kind = 'static'; type = 'Game.Diagnostics.MessageCollector'; path = 'Shared'; member = 'OnMessageUpdated' })
    )
    editor = @(
        (Target 'Editor UndoManager DidChange' @{ kind = 'static'; type = 'Game.MapEditor.MapEditorController'; path = 'Shared.MapEditor.UndoManager'; member = 'DidChange' }),
        (Target 'Panel window OnShownDidChange' @{ kind = 'objects'; type = 'RailroaderScenePatcher.UI.Window.ScenePatchWindow'; path = 'NativeWindow'; member = 'OnShownDidChange' }),
        (Target 'Panel window OnDidResize' @{ kind = 'objects'; type = 'RailroaderScenePatcher.UI.Window.ScenePatchWindow'; path = 'NativeWindow'; member = 'OnDidResize' })
    )
    gizmo = @(
        (Target 'EventBus WorldDidMoveEvent' @{ kind = 'eventBus'; type = 'Game.Events.WorldDidMoveEvent' })
    )
}
$targets = if ($PSCmdlet.ParameterSetName -ceq 'File') { @(Get-Content -LiteralPath $TargetsFile -Raw | ConvertFrom-Json -AsHashtable) }
           elseif ($Set -ceq 'all') { @($presets.world) + @($presets.editor) + @($presets.gizmo) }
           else { @($presets[$Set]) }
if (@(Get-ChildItem -LiteralPath $dir -Filter 'Handlers-*.request.json').Count) { throw "A handlers request is already pending in $dir" }

$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $dir "Handlers-$id.tmp"
$result = Join-Path $dir "Handlers-$id.result.json"
$body = [ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture); phase = $Phase; targets = @($targets) } | ConvertTo-Json -Depth 10 -Compress
[IO.File]::WriteAllText($temp, $body, [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "Handlers-$id.request.json"))
$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? probe disabled? see the Player log for '[GameTest PerformanceProbe]'): $result" }
if ($v.status -ceq 'rejected') { throw "Handlers request rejected: $($v.error) ($result)" }

'{0} frame {1}: {2} targets, status {3}' -f $Phase, $v.frame, @($v.targets).Count, $v.status
foreach ($t in $v.targets) {
    if ($t.ContainsKey('error')) { '  {0}: error {1}' -f $t.label, $t.error; continue }
    if ($t.ContainsKey('eventBus')) {
        $b = $t.eventBus
        $types = if ($b.listenerTypes.Count) { (@($b.listenerTypes.Keys | Sort-Object) | ForEach-Object { "$_ x$($b.listenerTypes[$_])" }) -join ', ' } else { 'none' }
        '  {0}: {1} subscribers, {2} patcher; listener types {3}' -f $t.label, $b.subscriberCount, $b.patcherHandlerCount, $types
        continue
    }
    if (!@($t.sources).Count) { '  {0}: no live source' -f $t.label; continue }
    foreach ($s in $t.sources) {
        $alive = if ($s.ContainsKey('sourceAlive') -and !$s.sourceAlive) { ' (destroyed)' } else { '' }
        $patcher = @($s.handlers | Where-Object { $_.effectiveAssembly -ceq 'RailroaderScenePatcher' -or $_.effectiveAssembly -clike 'RailroaderScenePatcher.*' } | ForEach-Object { $h = if ($_.ContainsKey('wraps')) { @($_.wraps)[0] } else { $_ }; "$($h.declaringType).$($h.method)" }) -join ', '
        '  {0}: {1} id {2}{3} [{4}]: {5} handlers, {6} patcher{7}' -f $t.label, $s.sourceType, $s.sourceInstanceId, $alive, $s.location, $s.handlerCount, $s.patcherHandlerCount, $(if ($patcher) { " ($patcher)" } else { '' })
    }
}
$result
