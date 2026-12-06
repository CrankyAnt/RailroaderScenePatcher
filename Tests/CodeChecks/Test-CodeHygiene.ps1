# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Checks code hygiene rules over the C# sources without building the mod:
# - every patcher log write goes through PatcherLog (except LogOutputs.cs);
# - no issue-named compile constant (ISSUE<N>_*) remains in compiled folders or Directory.Build.props;
# - no TextMesh Pro / label text GameObject is switched off via SetActive(false), which crashes RailroaderButton.Awake;
# - no C# test scans Src/ source files via File.ReadAllText / File.ReadAllLines / File.ReadLines;
# - no reflection or Harmony usage appears in Src/RailroaderScenePatcher.Core/ or in Src/RailroaderScenePatcher/ outside Railroader/
#   (unwrapping System.Reflection.TargetInvocationException is allowed);
# - no handwritten partial class, struct, or interface exists in Src/ or Tests/.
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

# 4. No source-scraping C# tests: forbid File.ReadAllText/ReadAllLines/ReadLines scanning Src/ inside Tests/**/*.cs.
$fileReadPattern = [regex]::new('\bFile\s*\.\s*(ReadAllText|ReadAllLines|ReadLines)\s*\(', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
$srcScanPattern = [regex]::new('["''][^"'']*(\bSrc[/\\]|^Src$|\*\.cs)["'']|Path\s*\.\s*Combine\s*\([^;]*["'']Src["'']', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
$selfPositiveScrape = 'var root = Path.Combine(baseDir, "Src"); var text = File.ReadAllText(Path.Combine(root, "Foo.cs"));'
$selfNegativeScrape = 'var text = File.ReadAllText(Path.Combine(tempDir, "scene-patches.json"));'
if (-not ($fileReadPattern.IsMatch($selfPositiveScrape) -and $srcScanPattern.IsMatch($selfPositiveScrape))) {
    Fail 'The source-scraping test check failed its positive self-test'
}
if ($fileReadPattern.IsMatch($selfNegativeScrape) -and $srcScanPattern.IsMatch($selfNegativeScrape)) {
    Fail 'The source-scraping test check failed its negative self-test'
}

$testFiles = Get-ChildItem -LiteralPath (Join-Path $Root 'Tests') -Recurse -File -Filter '*.cs' |
    Where-Object { -not (Is-BuildArtifact (Get-RelativePath $_.FullName)) }
if ($testFiles.Count -le 20) {
    Fail "The test-source scan read $($testFiles.Count) C# test files; expected >20"
}
foreach ($file in $testFiles) {
    $relative = Get-RelativePath $file.FullName
    $codeLines = [IO.File]::ReadAllLines($file.FullName) | Where-Object { -not $_.TrimStart().StartsWith('//', [StringComparison]::Ordinal) }
    $codeText = [string]::Join("`n", $codeLines)
    if ($fileReadPattern.IsMatch($codeText) -and $srcScanPattern.IsMatch($codeText)) {
        Fail "${relative}: C# test scrapes Src/ source files with File.ReadAllText/ReadAllLines/ReadLines"
    }
}

# 5. Reflection and Harmony boundary: forbidden in Src/RailroaderScenePatcher.Core/ and in Src/RailroaderScenePatcher/
#    outside Src/RailroaderScenePatcher/Railroader/. Unwrapping System.Reflection.TargetInvocationException reads no game internals.
$reflectionOrHarmony = [regex]::new(
    '\b(BindingFlags|GetField|GetFields|GetProperty|GetProperties|GetMethod|GetMethods|GetCustomAttributes?|FieldInfo|PropertyInfo|MethodInfo|MemberInfo|AccessTools|HarmonyLib|HarmonyHost|HarmonyMethod)\b|\bSystem\s*\.\s*Reflection\b|\bnew\s+Harmony\s*\(',
    [Text.RegularExpressions.RegexOptions]::CultureInvariant
)
$allowedReflection = [regex]::new('\bSystem\.Reflection\.TargetInvocationException\b', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
function Test-ReflectionOrHarmony([string]$line) { return $reflectionOrHarmony.IsMatch($allowedReflection.Replace($line, 'Exception')) }
if (-not (Test-ReflectionOrHarmony 'var f = typeof(Foo).GetField("x", BindingFlags.NonPublic);') -or
    -not (Test-ReflectionOrHarmony 'var h = new Harmony("id");') -or
    -not (Test-ReflectionOrHarmony 'readonly System.Reflection.FieldInfo field;') -or
    -not (Test-ReflectionOrHarmony 'using System.Reflection;')) {
    Fail 'The reflection/Harmony boundary check failed its positive self-test'
}
if ((Test-ReflectionOrHarmony 'var x = list.GetValueOrDefault("k");') -or
    (Test-ReflectionOrHarmony 'if (!(cause is System.Reflection.TargetInvocationException)) break;')) {
    Fail 'The reflection/Harmony boundary check failed its negative self-test'
}

$coreFiles = Get-ChildItem -LiteralPath (Join-Path $Root 'Src/RailroaderScenePatcher.Core') -Recurse -File -Filter '*.cs' |
    Where-Object { -not (Is-BuildArtifact (Get-RelativePath $_.FullName)) }
if ($coreFiles.Count -le 20) {
    Fail "The reflection/Harmony boundary scan read $($coreFiles.Count) core source files; expected >20"
}
$foundRailroaderFolder = $false
foreach ($file in @($modFiles) + @($coreFiles)) {
    $relative = Get-RelativePath $file.FullName
    if ($relative -match '^Src/RailroaderScenePatcher/Railroader/') {
        $foundRailroaderFolder = $true
        continue
    }
    $lines = [IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line.TrimStart().StartsWith('//', [StringComparison]::Ordinal)) { continue }
        if (Test-ReflectionOrHarmony $line) {
            Fail "${relative}:$($i + 1): reflection or Harmony usage outside Src/RailroaderScenePatcher/Railroader/: $($line.Trim())"
        }
    }
}
if (-not $foundRailroaderFolder) {
    Fail 'The reflection/Harmony boundary scan found no files under Src/RailroaderScenePatcher/Railroader/'
}

# 6. No handwritten partial types in Src/ or Tests/.
$partialType = [regex]::new('\bpartial\s+(class|struct|interface)\s+', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
if (-not $partialType.IsMatch('internal sealed partial class PatcherBehaviour : MonoBehaviour {')) {
    Fail 'The partial-type check failed its positive self-test'
}
if ($partialType.IsMatch([regex]::Replace('const string PartialSave = "partial class";', '@"(?:[^"]|"")*"|"(?:[^"\\]|\\.)*"', '""'))) {
    Fail 'The partial-type check failed its negative self-test'
}
foreach ($file in @($srcFiles) + @($testFiles)) {
    $relative = Get-RelativePath $file.FullName
    $lines = [IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line.TrimStart().StartsWith('//', [StringComparison]::Ordinal)) { continue }
        $withoutStrings = [regex]::Replace($line, '@"(?:[^"]|"")*"|"(?:[^"\\]|\\.)*"', '""')
        if ($partialType.IsMatch($withoutStrings)) {
            Fail "${relative}:$($i + 1): handwritten partial type is forbidden in Src/ and Tests/: $($line.Trim())"
        }
    }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAIL: $_" }
    exit 1
}
Write-Host "PASS: code hygiene checks passed across $($srcFiles.Count) Src files and $($testFiles.Count) test files (logging, constants, native button text, no source-scraping tests, reflection and Harmony boundary, no partial types)"
