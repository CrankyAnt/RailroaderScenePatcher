# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Copies the entry of one version in CHANGELOG.md to .github/release-notes.md; with -Check it only fails when the two differ.
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Join-Path $PSScriptRoot '../..'
$notes = [IO.Path]::GetFullPath((Join-Path $root '.github/release-notes.md'))
$inEntry = $false
$entry = @(foreach ($line in Get-Content -LiteralPath (Join-Path $root 'CHANGELOG.md')) {
    if ($line -match '^## ') { $inEntry = $line -match "^## $([regex]::Escape($Version))(\s|$)" }
    elseif ($inEntry) { $line }
})
$text = ($entry -join "`n").Trim()
if (-not $text) { throw "CHANGELOG.md has no text under a heading '## $Version'." }
$text += "`n"

if (-not $Check) { [IO.File]::WriteAllText($notes, $text) }
elseif (-not (Test-Path -LiteralPath $notes) -or [IO.File]::ReadAllText($notes).ReplaceLineEndings("`n") -cne $text) {
    throw ".github/release-notes.md differs from the $Version entry in CHANGELOG.md. Run Update-ReleaseNotes.ps1 -Version $Version."
}
