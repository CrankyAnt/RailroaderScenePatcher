<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

The helper mods and scripts under `Tools/` support testing and profiling. See [Use the development tools](use-test-tools.md) to build and install them.

## Helper mods

- **NativeObservation** (`Tools/NativeObservation`) records patcher traces and live culling, collider, crossing, animation, and inventory state. It writes `Evidence/<loadId>/observations.jsonl` and `culling/readout.jsonl`.
  - Enable patcher debug logging to verify load order, retry blocking, or live object state. For snapshots, replay, and focus, use `crankyant/fixed-placement-fixture-map`.
  - The crossing readout avoids `TrackSpan.Length` so it can't populate a stale route cache.
- **SceneFaultSwitch** (`Tools/SceneFaultSwitch`) arms one-shot mutation faults and persistent read faults.
  - Build the patcher with `-p:SceneFaults=true` (`SCENE_PATCHER_FAULTS`, output under `faults/`). Press `F9` to toggle the window.
  - Mutations before a fault change live game state. Writes from **Recheck** can also trigger `between-addition-steps`.
- **SceneFactsDump** (`Tools/SceneFactsDump`) captures live scene objects in `facts.jsonl.gz` with `Run-SceneFacts.ps1`. Compare captures with `Join-Presence.ps1`.
  - Use PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - Match captures from the same map, game build, and offline scene. Renderer visibility alone can't confirm the GPU drew an object.
- **TerrainHeightReadout** (`Tools/TerrainHeightReadout`) opens a read-only window with `F10`. It reads terrain height at map points **A** and **B** or at the cursor.
  - Wait for `Terrain updated` on **Changes** before reading. The raycast ignores buildings and reports `no built terrain tile` when the game hasn't built the tile.
- **VisualPartsViewer** (`Tools/VisualPartsViewer`) opens a Map Editor window with `Ctrl+F7`. It lists the renderers at a hierarchy path, inactive children and external construction targets included, with bounds in map coordinates. It hides renderers temporarily and writes no files.
- **PerformanceProbe** (`Tools/PerformanceProbe`) measures frame timing, watch and handler latency, geometry, audio, and UI metrics through `Request-*.ps1`.
  - `Request-FlightCheck.ps1` uses CameraHelper to fly a recorded route and report frame times per second.
  - A timed window patches product methods with Harmony. `Targets/ProbeTargets.cs` selects public core methods at compile time. `Targets/NamedTargets.cs` names internal and private methods by exact signature. Framework types carry no assembly prefix, so one signature holds on Mono and on .NET.
  - Every probe build runs `Tools/ProbeTargetCheck`, which fails the build unless each target resolves to exactly one method.
  - A missing required target disables the probe.
  - Methods that run once per candidate, ground point, or marker in every frame stay untimed, because timing thousands of calls a frame slows the frames it measures.
- **AudioCapture** (`Tools/AudioCapture`) records game audio with `Request-AudioCapture.ps1`. Use `Analyze-AudioCapture.ps1` to summarize a capture.
- **CameraHelper** (`Tools/CameraHelper`) uses `Request-Camera.ps1` to put the camera at repeatable positions.
  - A `route` request flies timed views by setting the view each frame (`set`) or using the game's own camera movement input (`input`).
