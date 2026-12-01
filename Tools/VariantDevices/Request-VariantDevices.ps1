#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# <RunsRoot>/current.json supplies runDirectory. That directory's deploy.json
# supplies the VariantDevices folder (variantDevices.requestDirectory).
#
# Script control of the GameTest variant-device helper for the current GameTest run (started with -VariantDevices).
#   Request-VariantDevices.ps1 -Status
#   Request-VariantDevices.ps1 -Create     builds the variant and the broken variant beneath the Allen crossing controller
#   Request-VariantDevices.ps1 -Remove     destroys both again
# Create runs only in the map editor with no unsaved changes; the devices carry HideFlags.DontSave and are destroyed on
# world unload. Every call prints the result lines and returns the result path.
[CmdletBinding(DefaultParameterSetName = 'Status')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Status')][switch]$Status,
    [Parameter(Mandatory, ParameterSetName = 'Create')][switch]$Create,
    [Parameter(Mandatory, ParameterSetName = 'Remove')][switch]$Remove,
    [ValidateRange(2, 120)][int]$TimeoutSeconds = 15,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Resolve-GameTestRunsRoot.ps1')
$current = Get-Content -LiteralPath (Join-Path $RunsRoot 'current.json') -Raw | ConvertFrom-Json
$deploy = Get-Content -LiteralPath (Join-Path $current.runDirectory 'deploy.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$deploy.ContainsKey('variantDevices') -or !$deploy.variantDevices.deployed) { throw 'The current run was started without -VariantDevices' }
$dir = $deploy.variantDevices.requestDirectory
if (!(Test-Path -LiteralPath $dir -PathType Container)) { throw "Request directory missing: $dir" }

$action = $PSCmdlet.ParameterSetName.ToLowerInvariant()
$id = [guid]::NewGuid().ToString('N')
$body = [ordered]@{ schemaVersion = 1; id = $id; issuedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture); action = $action }
$temp = Join-Path $dir "Variant-$id.tmp"
$result = Join-Path $dir "Variant-$id.result.json"
[IO.File]::WriteAllText($temp, ($body | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp, (Join-Path $dir "Variant-$id.request.json"))
$until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$v = $null
while ([DateTime]::UtcNow -lt $until) {
    if (Test-Path -LiteralPath $result -PathType Leaf) { try { $v = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable -DateKind String; break } catch { } }
    Start-Sleep -Milliseconds 200
}
if (!$v) { throw "No answer within $TimeoutSeconds s (world loaded? see Mods/VariantDevices/VariantDevices.log or '[GameTest VariantDevices]' in the Player log): $result" }
if ($v.status -cne 'ok') { throw "Variant request rejected: $($v.error) ($result)" }
$s = $v.state
switch ($action) {
    'create' {
        foreach ($d in $v.devices) {
            'created {0}' -f $d.path
            '  model {0}; lamp {1} key ''{2}'' (source ''{3}''); gate {4} speed {5} (source {6}); clip {7}; meshes {8} cube, {9} cylinder; game position {10}' -f $d.model, $d.lamp, $d.lampKey, $d.sourceLampKey, $d.gate, $d.gateSpeed, $d.sourceGateSpeed, $d.clip, $d.cubeMeshes, $d.cylinderMeshes, (@($d.gamePosition | ForEach-Object { ([double]$_).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) }) -join ', ')
        }
    }
    'remove' {
        if (@($v.removed).Count) { foreach ($p in $v.removed) { 'removed {0}' -f $p } } else { 'removed nothing (no test devices present)' }
    }
}
'state: world {0}, editor {1}, dirty {2}, controller {3}{4}; present {5}' -f $s.worldLoaded, $s.editor, $(if ($null -eq $s.dirty) { 'unknown' } else { $s.dirty }), $s.controllerFound, $(if ($s.controllerProblem) { " ($($s.controllerProblem))" } else { '' }), $(if (@($s.present).Count) { @($s.present) -join '; ' } else { 'none' })
$result
