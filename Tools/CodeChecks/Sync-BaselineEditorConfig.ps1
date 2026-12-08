# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Deterministically regenerates Src/.editorconfig, Tests/.editorconfig, and Tools/.editorconfig
# from Tests/CodeChecks/lint-baseline.json (analyzers). Never modifies lint-baseline.json.
param([string]$Root = (Join-Path $PSScriptRoot '../..'))
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath.TrimEnd('\', '/')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Sort-Ordinal([string[]]$items) {
    $list = [Collections.Generic.List[string]]::new()
    foreach ($item in $items) {
        if ($null -ne $item) { $list.Add($item) }
    }
    $list.Sort([StringComparer]::Ordinal)
    return ,$list.ToArray()
}

$baselinePath = Join-Path $Root 'Tests/CodeChecks/lint-baseline.json'
if (-not (Test-Path -LiteralPath $baselinePath -PathType Leaf)) {
    throw "Missing baseline file: $baselinePath"
}

$baselineObj = ([IO.File]::ReadAllText($baselinePath)) | ConvertFrom-Json
$analyzersMap = [Collections.Generic.Dictionary[string, string[]]]::new([StringComparer]::Ordinal)
if ($null -ne $baselineObj.analyzers) {
    foreach ($prop in $baselineObj.analyzers.PSObject.Properties) {
        $codes = Sort-Ordinal @($prop.Value)
        if ($codes.Count -eq 0) {
            throw "Empty analyzer diagnostic list for '$($prop.Name)' in Tests/CodeChecks/lint-baseline.json"
        }
        $analyzersMap[$prop.Name] = $codes
    }
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
foreach ($pair in @(
    @{ Prefix = 'Src/';   Path = 'Src/.editorconfig' },
    @{ Prefix = 'Tests/'; Path = 'Tests/.editorconfig' },
    @{ Prefix = 'Tools/'; Path = 'Tools/.editorconfig' }
)) {
    $sb = [Text.StringBuilder]::new()
    # REUSE-IgnoreStart
    [void]$sb.Append("# SPDX-FileCopyrightText: 2026 CrankyAnt`n")
    [void]$sb.Append("# SPDX-License-Identifier: MIT`n")
    # REUSE-IgnoreEnd
    [void]$sb.Append("# Shrink-only legacy analyzer baseline generated from Tests/CodeChecks/lint-baseline.json.`n")
    [void]$sb.Append("# Do not add files or diagnostics here; remove entries as legacy files are cleaned up.`n")

    $matchingKeys = [Collections.Generic.List[string]]::new()
    foreach ($k in $analyzersMap.Keys) {
        if ($k.StartsWith($pair.Prefix, [StringComparison]::Ordinal)) {
            $matchingKeys.Add($k)
        }
    }
    $matchingKeys.Sort([StringComparer]::Ordinal)

    foreach ($k in $matchingKeys) {
        $relUnderPrefix = $k.Substring($pair.Prefix.Length)
        [void]$sb.Append("`n[$relUnderPrefix]`n")
        foreach ($code in $analyzersMap[$k]) {
            [void]$sb.Append("dotnet_diagnostic.$code.severity = none`n")
        }
    }

    $outPath = Join-Path $Root ($pair.Path.Replace('/', '\'))
    [IO.File]::WriteAllText($outPath, $sb.ToString(), $utf8NoBom)
    Write-Host "Synced $($pair.Path) ($($matchingKeys.Count) files)"
}
