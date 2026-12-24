# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Builds RailroaderScenePatcher.zip from a clean checkout and the installed game, and checks it.
param(
    [Parameter(Mandatory)][string]$GameManaged,
    [string]$OutputDirectory = (Join-Path ([IO.Path]::GetTempPath()) 'RailroaderScenePatcherRelease')
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$name = 'RailroaderScenePatcher'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).ProviderPath
$changes = git -C $root status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'git status failed.' }
if ($changes) { throw "The checkout is not clean:`n$($changes -join "`n")" }
$commitTime = [DateTimeOffset]::Parse((git -C $root show -s --format=%cI HEAD), [cultureinfo]::InvariantCulture).ToUniversalTime()
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).SelectSingleNode('//Version').InnerText

$work = Join-Path ([IO.Path]::GetTempPath()) "$name-package-$([guid]::NewGuid().ToString('N'))"
try {
    # Without debug data the DLLs hold no path of this computer, so every checkout gives the same bytes.
    dotnet build (Join-Path $root "Src/$name") --configuration Release `
        "-p:GameManaged=$GameManaged" "-p:BuildArtifactsRoot=$work" -p:SceneFaults=false -p:DebugType=none | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

    $payload = Join-Path $work "$name/bin/Release/net472"
    $harmonyVersion = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root "Src/$name/$name.csproj"))).SelectSingleNode("//PackageReference[@Include='Lib.Harmony']").Version
    $assets = Get-Content -Raw -LiteralPath (Join-Path $work "$name/obj/project.assets.json") | ConvertFrom-Json -AsHashtable
    $harmonyLicense = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ "lib.harmony/$harmonyVersion/LICENSE" } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $harmonyLicense) { throw "The restored package Lib.Harmony $harmonyVersion holds no LICENSE." }
    New-Item -ItemType Directory -Path (Join-Path $payload 'Licenses') | Out-Null
    Copy-Item -LiteralPath $harmonyLicense -Destination (Join-Path $payload 'Licenses/Harmony.txt')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Harmony-merged-code.txt') -Destination (Join-Path $payload 'Licenses')
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE.md') -Destination $payload

    $zip = Join-Path (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName "$name.zip"
    Remove-Item -LiteralPath $zip -ErrorAction Ignore
    $files = [string[]]@(Get-ChildItem -LiteralPath $payload -Recurse -File |
        ForEach-Object { [IO.Path]::GetRelativePath($payload, $_.FullName).Replace('\', '/') })
    [Array]::Sort($files, [StringComparer]::Ordinal)
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($file in $files) {
            $entry = $archive.CreateEntry("$name/$file")
            $entry.LastWriteTime = $commitTime
            $stream = $entry.Open()
            try { $stream.Write([IO.File]::ReadAllBytes((Join-Path $payload $file))) } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }

    & (Join-Path $PSScriptRoot 'Test-ReleasePackage.ps1') -Zip $zip -Version $version
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Ignore
}
