#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
# Verifier of the shared release part. CI passes only the directory of the submitted files; the tag is an input of the
# manual start. For a check on this computer, pass the tag as the second argument.
set -euo pipefail

files=$1
tag=${2:-$(jq -er .inputs.tag "$GITHUB_EVENT_PATH")}
version=${tag#beta-}
version=${version#v}
tools=$(dirname -- "${BASH_SOURCE[0]}")

pwsh -NoProfile -File "$tools/Test-ReleasePackage.ps1" -Zip "$files/RailroaderScenePatcher.zip" -Version "$version"
pwsh -NoProfile -File "$tools/Update-ReleaseNotes.ps1" -Version "$version" -Check
