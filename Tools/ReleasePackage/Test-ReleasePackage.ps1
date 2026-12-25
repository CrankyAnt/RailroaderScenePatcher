# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Fails unless the ZIP holds exactly the files that .github/ci-config.yml declares for it, states the version and is no fault build.
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$zipPath = (Resolve-Path -LiteralPath $Zip).ProviderPath
$zipName = [IO.Path]::GetFileName($zipPath)
$inList = $false
$declared = @(foreach ($line in Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../.github/ci-config.yml')) {
    if ($line -match "^\s+$([regex]::Escape($zipName)):\s*$") { $inList = $true }
    elseif ($inList -and $line -match '^\s+- (.+?)\s*$') { $Matches[1] }
    else { $inList = $false }
})
if ($declared.Count -eq 0) { throw "The CI configuration declares no files for $zipName." }

$problems = [Collections.Generic.List[string]]::new()
$archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = @($archive.Entries | ForEach-Object FullName)
    foreach ($difference in Compare-Object ($declared | Select-Object -Unique) $names -CaseSensitive) {
        $problems.Add(($difference.SideIndicator -eq '=>' ? 'undeclared file: ' : 'missing file: ') + $difference.InputObject)
    }
    foreach ($entry in $archive.Entries) {
        $buffer = [IO.MemoryStream]::new()
        $stream = $entry.Open()
        try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
        if ($entry.FullName -ceq 'RailroaderScenePatcher/Info.json') {
            $stated = ([Text.Encoding]::UTF8.GetString($buffer.ToArray()) | ConvertFrom-Json).version
            if ($stated -cne $Version) { $problems.Add("Info.json states version $stated, not $Version") }
        }
        # Only a build with SceneFaults=true compiles the type FaultInjection.
        if ($entry.Name -like '*.dll' -and [Text.Encoding]::Latin1.GetString($buffer.ToArray()).Contains('FaultInjection')) {
            $problems.Add("fault build: $($entry.FullName)")
        }
    }
} finally { $archive.Dispose() }

if ($problems.Count -gt 0) { throw "$zipName is not releasable:`n$($problems -join "`n")" }
Write-Output "$zipName $Version is complete: $($names.Count) files, SHA-256 $((Get-FileHash -LiteralPath $zipPath).Hash.ToLowerInvariant())"
