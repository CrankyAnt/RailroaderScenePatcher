<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

The helper mods and scripts under `Tools/` support testing and profiling. See [Use the development tools](use-test-tools.md) to build and install them.

## Helper mods

- **NativeObservation** (`Tools/NativeObservation`) records patcher traces and live culling, collider, crossing, animation, and inventory state.
  - The crossing readout avoids `TrackSpan.Length` so it can't populate a stale route cache.
- **SceneFaultSwitch** (`Tools/SceneFaultSwitch`) arms one-shot mutation faults and persistent read faults.
  - Build the patcher with `-p:SceneFaults=true` (`SCENE_PATCHER_FAULTS`, output under `faults/`). Press `F9` to toggle the window.
  - Mutations before a fault change live game state. Writes from **Recheck** can also trigger `between-addition-steps`.
- **SceneFactsDump** (`Tools/SceneFactsDump`) captures live scene objects in `facts.jsonl.gz` with `Run-SceneFacts.ps1`. Compare captures with `Join-Presence.ps1`.
  - Use PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - `WorldTransformer.OnEnable` resets the origin offset before it sets `_checkCoroutine`, so the dump trusts the offset only after that (`Tools/SceneFactsDump/Native.cs:81`).
  - Match captures from the same map, game build, and offline scene.
  - `isVisibleAnyCamera` is Unity's culling result, not GPU output, which the dump doesn't measure (`Tools/SceneFactsDump/Snapshot.cs:545`, `:385`).
- **TerrainHeightReadout** (`Tools/TerrainHeightReadout`) opens a read-only window with `F10`. It reads terrain height at map points **A** and **B** or at the cursor.
  - Wait for `Terrain updated` on **Changes** before reading. The raycast ignores buildings and reports `no built terrain tile` for an unbuilt tile.
- **VisualPartsViewer** (`Tools/VisualPartsViewer`) opens a Map Editor window with `Ctrl+F7`. It lists renderers below a hierarchy path, inactive ones included, plus linked construction targets outside it, with bounds in map coordinates (`Tools/VisualPartsViewer/RendererInventory.cs:66`, `:72`).
- **PerformanceProbe** (`Tools/PerformanceProbe`) measures frame timing, watch and handler latency, geometry, audio, and UI metrics through `Request-*.ps1`.
  - `Request-FlightCheck.ps1` uses CameraHelper to fly a recorded route and report frame times per second.
  - A timed window patches product methods with Harmony. `Targets/ProbeTargets.cs` selects public core methods at compile time. `Targets/NamedTargets.cs` names internal and private methods by exact signature. Framework types carry no assembly prefix, so one signature holds on Mono and .NET.
  - Every probe build runs `Tools/ProbeTargetCheck`, which fails the build unless each patcher target resolves to exactly one method. Game and Unity targets resolve only at runtime, and a missing required target disables the probe.
  - Methods that run per candidate, ground point, or marker every frame stay untimed, because timing thousands of calls slows the measured frames.
- **AudioCapture** (`Tools/AudioCapture`) records game audio with `Request-AudioCapture.ps1`.
- **CameraHelper** (`Tools/CameraHelper`) uses `Request-Camera.ps1` to put the camera at repeatable positions.
  - A `route` request flies timed views by setting the view each frame (`set`) or through the game's camera movement input (`input`).
  - The game overwrites its movement input in `Update`, so `input` writes it in `LateUpdate` (`Tools/CameraHelper/CameraHelper.cs:132`).
