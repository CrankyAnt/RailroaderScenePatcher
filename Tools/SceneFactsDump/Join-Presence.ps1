# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]]$SnapshotDirectory,
    [Parameter(Mandatory)][string]$OutputFile
)

$ErrorActionPreference = 'Stop'
$views = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
$inventory = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
$unresolved = [Collections.Generic.List[object]]::new()
$results = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$folders = @(foreach ($directory in $SnapshotDirectory) {
    foreach ($result in Get-ChildItem -LiteralPath $directory -Filter '*.result.json' -File) { $null = $results.Add($result.FullName) }
    Get-ChildItem -LiteralPath $directory -Directory
})
foreach ($folder in $folders | Sort-Object FullName) {
    $manifestPath = Join-Path $folder.FullName 'manifest.json'
    if (!(Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Missing manifest in $($folder.FullName)" }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.status -cne 'complete' -or $manifest.schemaVersion -ne 2 -or
        $manifest.comparisonReliable -isnot [bool] -or
        $manifest.offlineIdentity.sceneSha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw "Expected a complete schema 2 manifest with reliability and identity evidence in $manifestPath"
    }
    if ($manifest.label -cnotmatch '^[A-Za-z0-9_-]{1,64}$') { throw "Invalid snapshot label in $manifestPath" }
    $resultPath = Join-Path $folder.Parent.FullName ($manifest.label + '.result.json')
    if (!$results.Remove($resultPath)) { throw "Missing request result for $manifestPath" }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json -AsHashtable
    if ($result.status -cne 'success' -or $result.label -cne $manifest.label -or
        $result.snapshotDirectory -cne $folder.Name -or
        (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash -ine $result.manifestSha256) {
        throw "Expected a matching, successful request result in $resultPath"
    }
    $factsPath = Join-Path $folder.FullName 'facts.jsonl.gz'
    if ((Get-FileHash -LiteralPath $factsPath -Algorithm SHA256).Hash -ine $manifest.factsSha256) {
        throw "Facts hash does not match $manifestPath"
    }

    $viewId = $folder.Name
    if ($views.ContainsKey($viewId)) { throw "Duplicate snapshot folder name '$viewId'" }
    if (!$manifest.worldId -or !$manifest.label -or !$manifest.mapId -or
        !$manifest.gameVersion -or !$manifest.assemblies.gameSha256) {
        throw "Missing world, label, map or game build in $manifestPath"
    }
    $serializedScope = ConvertTo-Json -InputObject @(
        $manifest.gameVersion, $manifest.assemblies.gameSha256, $manifest.offlineIdentity.sceneSha256
    ) -Compress
    $nativeScope = ConvertTo-Json -InputObject @($manifest.mapId, $serializedScope) -Compress
    $canCompare = $manifest.comparisonReliable -and $manifest.selfCheck.stable -and
        $manifest.selfCheck.countMatches -and $manifest.selfCheck.objectErrors -eq 0 -and
        $manifest.cameraMovedDuringSampling -ceq $false -and
        $manifest.terrainAtStart.idle -ceq $true -and $manifest.terrainAtEnd.idle -ceq $true
    $view = [ordered]@{
        id = $viewId
        worldId = $manifest.worldId
        label = $manifest.label
        mode = $manifest.mode
        mapId = $manifest.mapId
        gameAssemblySha256 = $manifest.assemblies.gameSha256
        offlineSceneSha256 = $manifest.offlineIdentity.sceneSha256
        cameraMapPosition = $manifest.camera.mapPosition
        cameraMoved = $manifest.cameraMovedDuringSampling
        terrainAtStart = $manifest.terrainAtStart
        terrainAtEnd = $manifest.terrainAtEnd
        comparisonReliable = $canCompare
    }
    $maybe = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $views.Add($viewId, @{ metadata = $view; serializedScope = $serializedScope; nativeScope = $nativeScope; maybe = $maybe })
    $file = [IO.File]::OpenRead($factsPath)
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionMode]::Decompress)
    $lines = [IO.StreamReader]::new($gzip)
    try {
        $seenIds = [Collections.Generic.HashSet[long]]::new()
        while ($null -ne ($line = $lines.ReadLine())) {
            if (!$line.StartsWith('{"kind":"object",', [StringComparison]::Ordinal)) { continue }
            $row = ConvertFrom-Json -InputObject $line -AsHashtable -Depth 100
            if (!$seenIds.Add([long]$row.id) -or !$row.identity.key) {
                throw "Missing or duplicate object identity in $factsPath"
            }
            $identity = $row.identity
            $observation = [ordered]@{
                id = $row.id
                presence = $(if ($row.presentInScene) { 'present' } else { 'enumerated-with-read-error' })
                comparisonReliable = $canCompare
                active = $row.activeInHierarchy
                cameraDistance = $row.cameraDistance
                activeEnabledRenderers = $row.activeEnabledRenderers
                visibleRenderersAnyCamera = $row.visibleRenderersAnyCamera
            }
            if ($identity.joinable -cne $true) {
                if ($identity.candidateKey) { $null = $maybe.Add([string]$identity.candidateKey) }
                $unresolved.Add([ordered]@{ kind = 'unjoined'; viewId = $viewId; identity = $identity; observation = $observation })
                continue
            }
            if (($identity.status -ceq 'confirmed' -and !$identity.offlinePathId) -or
                ($identity.status -ceq 'generated' -and !$identity.nativeDataId) -or
                $identity.status -cnotin @('confirmed', 'generated')) {
                throw "Invalid joinable identity for instance $($row.id) in $factsPath"
            }
            $key = [string]$identity.key
            $scopeName = if ($identity.status -ceq 'confirmed') { 'serializedScope' } else { 'nativeScope' }
            $scope = $views[$viewId][$scopeName]
            $scopedKey = $scopeName + $scope + $key
            if (!$inventory.ContainsKey($scopedKey)) {
                $inventory[$scopedKey] = @{
                    identity = $identity
                    scope = $scope
                    scopeName = $scopeName
                    gameAssemblySha256 = $view.gameAssemblySha256
                    mapId = $(if ($scopeName -eq 'nativeScope') { $view.mapId })
                    positions = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
                }
            }
            $observation['sceneAsset'] = $identity.sceneAsset
            $observation['path'] = $identity.path
            $observation['siblingIndexes'] = $identity.siblingIndexes
            if (!$inventory[$scopedKey].positions.TryAdd($viewId, $observation)) {
                throw "Duplicate joinable key $key in $factsPath"
            }
        }
        if ($seenIds.Count -ne $manifest.selfCheck.rows) { throw "Object row count does not match $manifestPath" }
    }
    finally { $lines.Dispose() }
}

if ($results.Count -gt 0) { throw "Request results without a successful snapshot directory: $($results -join ', ')" }
if ($views.Count -eq 0) { throw "No complete snapshots found in $SnapshotDirectory" }
$out = [IO.File]::Open([IO.Path]::GetFullPath($OutputFile), [IO.FileMode]::CreateNew)
$gzipOut = [IO.Compression.GZipStream]::new($out, [IO.Compression.CompressionLevel]::Fastest)
$writer = [IO.StreamWriter]::new($gzipOut, [Text.UTF8Encoding]::new($false))
try {
    $orderedViews = @($views.Keys | Sort-Object)
    $metadata = @($orderedViews | ForEach-Object { $views[$_].metadata })
    $writer.WriteLine((ConvertTo-Json -InputObject ([ordered]@{ kind = 'views'; views = $metadata }) -Compress -Depth 10))
    foreach ($scopedKey in ($inventory.Keys | Sort-Object)) {
        $entry = $inventory[$scopedKey]
        $identity = $entry.identity
        $positions = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
        foreach ($viewId in $orderedViews) {
            $view = $views[$viewId]
            if ($view[$entry.scopeName] -cne $entry.scope) { continue }
            $positions[$viewId] = $entry.positions[$viewId] ?? @{
                presence = $(if ($view.maybe.Contains([string]$identity.key)) { 'unresolved-in-census' }
                    elseif (!$view.metadata.comparisonReliable) { 'unknown-unreliable-census' }
                    else { 'absent-from-keyed-census' })
                comparisonReliable = $view.metadata.comparisonReliable
            }
        }
        $record = [ordered]@{
            kind = 'object'
            key = $identity.key
            status = $identity.status
            gameAssemblySha256 = $entry.gameAssemblySha256
            mapId = $entry.mapId
            offlineSceneSha256 = $identity.offlineSceneSha256
            offlinePathId = $identity.offlinePathId
            nativeSection = $identity.nativeSection
            nativeDataId = $identity.nativeDataId
            positions = $positions
        }
        $writer.WriteLine((ConvertTo-Json -InputObject $record -Compress -Depth 20))
    }
    foreach ($record in $unresolved) {
        $writer.WriteLine((ConvertTo-Json -InputObject $record -Compress -Depth 20))
    }
}
finally { $writer.Dispose() }
