#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Build within a resource slot and check the helper's metadata offline.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameManaged,
    [string]$BuildArtifactsRoot = (Join-Path ([IO.Path]::GetTempPath()) 'RailroaderScenePatcherBuild')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$GameManaged = (Resolve-Path -LiteralPath $GameManaged).Path
$BuildArtifactsRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildArtifactsRoot)
$project = Join-Path $PSScriptRoot 'ControlWarning.csproj'
$output = Join-Path $BuildArtifactsRoot 'ControlWarning/bin/Release/net472'

dotnet build $project --configuration Release "-p:GameManaged=$GameManaged" "-p:BuildArtifactsRoot=$BuildArtifactsRoot"
if ($LASTEXITCODE) { throw 'ControlWarning build failed' }
$dll = Join-Path $output 'ControlWarning.dll'
$infoPath = Join-Path $output 'Info.json'
$extra = @(Get-ChildItem -LiteralPath $output -File | Where-Object { $_.Name -cnotin ('ControlWarning.dll', 'Info.json') })
if ($extra.Count) { throw "Unexpected build output: $($extra.Name -join ', ')" }

function Open-Metadata([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    return @{ Stream = $stream; Reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe) }
}

# 1. The installed game exposes MessageLog.Warning(originator, description, source, deduplicationKey).
$game = Open-Metadata (Join-Path $GameManaged 'Railroader.dll')
try {
    $md = $game.Reader; $found = $null
    foreach ($th in $md.TypeDefinitions) {
        $t = $md.GetTypeDefinition($th)
        if ($md.GetString($t.Namespace) -ne 'Game.Diagnostics' -or $md.GetString($t.Name) -ne 'MessageLog') { continue }
        foreach ($mh in $t.GetMethods()) {
            $m = $md.GetMethodDefinition($mh)
            if ($md.GetString($m.Name) -ne 'Warning') { continue }
            $found = @(foreach ($ph in $m.GetParameters()) { $p = $md.GetParameter($ph); if ($p.SequenceNumber -gt 0) { $md.GetString($p.Name) } }) -join ','
        }
    }
    if ($found -cne 'originator,description,source,deduplicationKey') { throw "Unexpected MessageLog.Warning parameters: $found" }
} finally { $game.Stream.Dispose() }

# 2. The helper calls exactly that four-argument method and carries the control strings.
$helper = Open-Metadata $dll
try {
    $md = $helper.Reader; $calls = 0
    foreach ($rh in $md.MemberReferences) {
        $r = $md.GetMemberReference($rh)
        if ($md.GetString($r.Name) -ne 'Warning' -or $r.Parent.Kind -ne [System.Reflection.Metadata.HandleKind]::TypeReference) { continue }
        $tr = $md.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$r.Parent)
        if ($md.GetString($tr.Namespace) -ne 'Game.Diagnostics' -or $md.GetString($tr.Name) -ne 'MessageLog') { continue }
        $blob = $md.GetBlobReader($r.Signature); $null = $blob.ReadSignatureHeader()
        if ($blob.ReadCompressedInteger() -ne 4) { throw 'MessageLog.Warning reference does not take four arguments' }
        $calls++
    }
    if ($calls -ne 1) { throw "Expected one MessageLog.Warning reference, found $calls" }
    $strings = @(); $h = [System.Reflection.Metadata.Ecma335.MetadataTokens]::UserStringHandle(1)
    while (!$h.IsNil) { $strings += $md.GetUserString($h); $h = [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetNextHandle($md, $h) }
    foreach ($s in 'Issue47 control', 'unrelated-control', 'Unrelated warning must remain', 'GameTest control helper') {
        if ($strings -cnotcontains $s) { throw "Control string missing from helper: $s" }
    }
} finally { $helper.Stream.Dispose() }

$info = Get-Content -LiteralPath $infoPath -Raw | ConvertFrom-Json
if ($info.identifier -cne 'crankyant/gametest-control-warning' -or (@($info.assemblies) -join ',') -cne 'ControlWarning.dll') { throw 'Info.json identity or assemblies changed' }
'Offline checks passed: game Warning(originator, description, source, deduplicationKey); one 4-argument call; control strings present; Info.json identity'
foreach ($f in $dll, $infoPath) { Get-FileHash -LiteralPath $f -Algorithm SHA256 | ForEach-Object { '{0} {1}' -f (Split-Path $_.Path -Leaf), $_.Hash } }
