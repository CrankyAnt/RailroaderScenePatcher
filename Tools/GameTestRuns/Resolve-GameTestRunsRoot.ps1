# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Dot-source this helper with a RunsRoot parameter in scope. It fills an empty
# RunsRoot from the caller's GameTestDataRoot or the GAMETEST_DATAROOT environment variable.
if (!$RunsRoot) {
    $callerDataRoot = Get-Variable -Name GameTestDataRoot -ValueOnly -ErrorAction SilentlyContinue
    $dataRoot = if ($callerDataRoot) { [string]$callerDataRoot } else { $env:GAMETEST_DATAROOT }
    if (!$dataRoot) { throw 'Pass -RunsRoot, set $GameTestDataRoot in the calling PowerShell scope, or set GAMETEST_DATAROOT.' }
    $RunsRoot = Join-Path $dataRoot 'Runs'
}
