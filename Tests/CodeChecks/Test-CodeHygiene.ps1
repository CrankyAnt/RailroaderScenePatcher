# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Checks code hygiene rules over the C# sources without building the mod:
# - every patcher log write goes through PatcherLog (except LogOutputs.cs);
# - no issue-named compile constant (ISSUE<N>_*) remains in compiled folders or Directory.Build.props;
# - no TextMesh Pro / label text GameObject is switched off via SetActive(false), which crashes RailroaderButton.Awake.
param([string]$Root = (Join-Path $PSScriptRoot '../..'))
$Root = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $Root).ProviderPath)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$failures = [Collections.Generic.List[string]]::new()
function Fail([string]$message) { $failures.Add($message) }

function Get-RelativePath([string]$fullPath) {
    return $fullPath.Substring($Root.Length + 1).Replace('\', '/')
}

function Is-BuildArtifact([string]$relativePath) {
    $parts = $relativePath.Split('/')
    return ($parts -contains 'bin') -or ($parts -contains 'obj')
}

# 1. Every patcher log write goes through PatcherLog.
$directWrite = [regex]::new(
    '\bDebug\s*\.\s*Log\w*\s*\(|\.Log\s*\.\s*(Info|Warning|Error|Debug)\s*\(|\bMessageLog\s*\.|\bIModLogger\b|\bConsole\s*\.\s*(Write|Error|Out)|\bTrace\s*\.\s*Write|\bFileLog\b|logMessageReceived',
    [Text.RegularExpressions.RegexOptions]::CultureInvariant
)
$srcFiles = Get-ChildItem -LiteralPath (Join-Path $Root 'Src') -Recurse -File -Filter '*.cs' |
    Where-Object { -not (Is-BuildArtifact (Get-RelativePath $_.FullName)) }

$foundLogOutputs = $false
foreach ($file in $srcFiles) {
    $relative = Get-RelativePath $file.FullName
    if ($relative -match '^Src/RailroaderScenePatcher/(.+/)?LogOutputs\.cs$') {
        $foundLogOutputs = $true
        continue
    }
    $lines = [IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line.TrimStart().StartsWith('//', [StringComparison]::Ordinal)) { continue }
        if ($directWrite.IsMatch($line)) {
            Fail "${relative}:$($i + 1): direct log write bypasses PatcherLog: $($line.Trim())"
        }
    }
}
if ($srcFiles.Count -le 50 -or -not $foundLogOutputs) {
    Fail "The log-source scan read $($srcFiles.Count) source files (LogOutputs found: $foundLogOutputs); expected >50 sources including LogOutputs.cs"
}

# 2. No issue-named compile constant (ISSUE<N>_*) remains.
$issueConstant = [regex]::new('\bISSUE[0-9]+_[A-Z_]*', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
$compiledFolders = @('Src/RailroaderScenePatcher.Core', 'Src/RailroaderScenePatcher', 'Tests/RailroaderScenePatcher.Core.Tests')
$extensions = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($ext in @('.cs', '.csproj', '.props', '.targets', '.json')) { [void]$extensions.Add($ext) }

$tracked = [Collections.Generic.List[string]]::new()
foreach ($folder in $compiledFolders) {
    $folderPath = Join-Path $Root $folder
    $folderCount = 0
    foreach ($file in Get-ChildItem -LiteralPath $folderPath -Recurse -File) {
        if (-not $extensions.Contains($file.Extension)) { continue }
        $relative = Get-RelativePath $file.FullName
        if (Is-BuildArtifact $relative) { continue }
        $tracked.Add($file.FullName)
        $folderCount++
    }
    if ($folderCount -eq 0) {
        Fail "The constant scan found no files in $folder"
    }
}
$buildProps = Join-Path $Root 'Directory.Build.props'
if (Test-Path -LiteralPath $buildProps -PathType Leaf) { $tracked.Add($buildProps) }

foreach ($filePath in $tracked) {
    $relative = Get-RelativePath $filePath
    $text = [IO.File]::ReadAllText($filePath)
    foreach ($m in $issueConstant.Matches($text)) {
        Fail "${relative}: issue-named compile constant remains: $($m.Value)"
    }
}

# 3. No TextMesh Pro / label text GameObject is switched off via SetActive(false).
$switchedOffText = [regex]::new(
    '(TMP_Text|\b\w*(label|text|Label|Text)\b)[^;]*\.gameObject\s*\.\s*SetActive\s*\(\s*false\s*\)',
    [Text.RegularExpressions.RegexOptions]::CultureInvariant
)
if (-not $switchedOffText.IsMatch('foreach (var label in segment.GetComponentsInChildren<TMP_Text>(true)) label.gameObject.SetActive(false);')) {
    Fail 'The native-button text check failed its positive self-test'
}
if ($switchedOffText.IsMatch('if (entry != null) { entry.SetActive(false); UnityEngine.Object.Destroy(entry); }')) {
    Fail 'The native-button text check failed its negative self-test'
}

$modFiles = Get-ChildItem -LiteralPath (Join-Path $Root 'Src/RailroaderScenePatcher') -Recurse -File -Filter '*.cs' |
    Where-Object { -not (Is-BuildArtifact (Get-RelativePath $_.FullName)) }
foreach ($file in $modFiles) {
    $relative = Get-RelativePath $file.FullName
    $lines = [IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line.TrimStart().StartsWith('//', [StringComparison]::Ordinal)) { continue }
        if ($switchedOffText.IsMatch($line)) {
            Fail "${relative}:$($i + 1): switches off a text object inside a native control (breaks RailroaderButton.Awake): $($line.Trim())"
        }
    }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAIL: $_" }
    exit 1
}
Write-Host "PASS: every patcher log write goes through PatcherLog, no issue-named compile constant remains, and no native control text object is switched off ($($srcFiles.Count) C# files checked)"
