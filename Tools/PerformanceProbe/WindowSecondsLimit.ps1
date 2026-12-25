# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Dot-source this file. It sets $WindowSecondsLimit, the longest window of the probe, from PerformanceProbe.csproj.
$WindowSecondsLimit = [int](Select-Xml -LiteralPath (Join-Path $PSScriptRoot 'PerformanceProbe.csproj') -XPath '//WindowSecondsLimit').Node.InnerText
