<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

Helper mods and scripts for testing and profiling. Never shipped with the production mod.

## Shared build pattern

Build any tool mod outside the repo against the installed game assemblies:

```powershell
dotnet build Tools/<Tool> -c Release -p:GameManaged="<Railroader_Data/Managed>" -p:BuildArtifactsRoot="<dir>"
```

## Helper mods

- **NativeObservation** (`Tools/NativeObservation`): records patcher traces, snapshots, and culling/collider/crossing/animation/inventory readouts into `Evidence/`.
  - Requires isolated `-homedir`, matching mod folder, and patcher debug logging on (`Tools/FixedPlacementJourney/TestHome.ps1`).
  - Parses `Attempt trace: ` live via `Application.logMessageReceived`; snapshots/replay/focus require `crankyant/fixed-placement-fixture-map`.
  - Crossing readout avoids `TrackSpan.Length` to prevent building stale route caches; summarize via `Summarize-Attempts.ps1`.
- **SceneFaultSwitch** (`Tools/SceneFaultSwitch`): arms one-shot mutation faults (`after-mutation`, `during-restoration`, `between-addition-steps`) and persistent read faults (`unreadable-group`, `unreadable-parts`).
  - Requires patcher built with `-p:SceneFaults=true` (`SCENE_PATCHER_FAULTS`, outputs under `faults/`); toggle window with `F9`.
  - Injected mutations leave real native state; **Recheck** coverage writes also trigger `between-addition-steps`.
- **SceneFactsDump** (`Tools/SceneFactsDump`): surveys live scene objects into `facts.jsonl.gz` via `Run-SceneFacts.ps1` and compares captures with `Join-Presence.ps1`.
  - Needs PowerShell 7.5+, `py -3.13`, SHA-256 allowlisted binaries, and a disposable GameTest home.
  - Matches are scoped to one map/build/offline scene; renderer visibility does not prove GPU draw.
- **TerrainHeightReadout** (`Tools/TerrainHeightReadout`): read-only `F10` window sampling map-coordinate terrain height at points **A**/**B** or cursor.
  - Wait for **Changes** `Terrain updated` before reading; raycast ignores buildings and reports `no built terrain tile` when unbuilt.
- **PerformanceProbe** (`Tools/PerformanceProbe`): measures frame timing, watch/handler latency, geometry, audio, and UI metrics via `Request-*.ps1`.
- **AudioCapture** (`Tools/AudioCapture`): captures game audio waveforms via `Request-AudioCapture.ps1` and summarizes with `Analyze-AudioCapture.ps1`.
- **CameraHelper** (`Tools/CameraHelper`): positions the game camera reproducibly for automated journeys via `Request-Camera.ps1`.
