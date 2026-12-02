<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# SceneFactsDump

SceneFactsDump is a development mod that observes live Railroader scene objects. It records
positions, components, reflected fields, and Unity references in `facts.jsonl.gz`. Each
capture includes a manifest with the world, camera, terrain, and reliability checks, plus
a survey camera plan. `Export-SceneIdentity.py` exports the offline scene identity index
used to match objects across captures.

## Build

From the repository root, set `GameManaged` to the installed game's `Railroader_Data/Managed`
directory and choose an output root outside the repository.

```powershell
dotnet build Tools/SceneFactsDump --configuration Release "-p:GameManaged=$gameManaged" "-p:BuildArtifactsRoot=$artifacts"
$buildDirectory = Join-Path $artifacts 'SceneFactsDump/bin/Release/net472'
```

## Capture and compare

Close Railroader. Use PowerShell 7.5 or later, the Windows `py -3.13` launcher, and a
GameTest launcher that supports `-SceneFactsDump` and `-SceneFactsMode`. GameTest must accept
the SHA-256 hashes of both helper files in the build directory. Use a disposable GameTest
home. GameTest clears its mod and save folders and rewrites its preferences.

```powershell
& ./Tools/SceneFactsDump/Run-SceneFacts.ps1 -GameTestScript $gameTestScript `
    -GameTestDataRoot $gameTestDataRoot -BuildDirectory $buildDirectory `
    -IdentityDatabase $identityDatabase -Commit $commit
```

Pass the SQLite object-facts database for the installed scene and the full commit SHA
of the checkout GameTest should use. The tool's checkout is the default. Pass
`-Worktree` to use another checkout.

Open **Issue39 fixed placement** in Map Editor first, then in a new Sandbox game
when prompted. Wait for the Strategy camera before confirming each prompt. The
script surveys the editor and reuses the same sites in both modes. It captures the
first site at 40 m and 500 m and the remaining sites at 40 m. Leave the camera
alone during capture. Quit without saving when prompted so GameTest can collect
the evidence.

```powershell
& ./Tools/SceneFactsDump/Join-Presence.ps1 -SnapshotDirectory $editorOutput, $sandboxOutput `
    -OutputFile $comparisonFile
```

Pass the collected SceneFactsDump output directories. The join verifies each capture's
result and facts hash. Use the manifest's `selfCheck` and `comparisonReliable` when
interpreting the output. Object identity matches are scoped to a specific map, game
build, and offline scene. Renderer visibility and bulk registrations are indicators
of scene state. They cannot establish which objects the GPU drew. Captures consume
frame time, memory, and disk space.
