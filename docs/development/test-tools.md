<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

The helper mods and scripts under `Tools/` support testing and profiling. They stay out of the mod package. See [Use the development tools](use-test-tools.md) to build and install them.

## Helper mods

- **NativeObservation** (`Tools/NativeObservation`) records patcher traces and live culling, collider, crossing, animation, and inventory state. It writes `Evidence/<loadId>/observations.jsonl` and `culling/readout.jsonl`.
  - Enable patcher debug logging to verify load order, retry blocking, or live object state. For snapshots, replay, and focus, use `crankyant/fixed-placement-fixture-map`.
  - It reads `Attempt trace: ` through `Application.logMessageReceived`. The crossing readout avoids `TrackSpan.Length` so it can't populate a stale route cache.
- **SceneFaultSwitch** (`Tools/SceneFaultSwitch`) arms one-shot mutation faults (`after-mutation`, `during-restoration`, `between-addition-steps`) and persistent read faults (`unreadable-group`, `unreadable-parts`).
  - Build the patcher with `-p:SceneFaults=true` (`SCENE_PATCHER_FAULTS`, output under `faults/`). Press `F9` to toggle the window.
  - Mutations before a fault change live game state. Writes from **Recheck** can also trigger `between-addition-steps`.
- **SceneFactsDump** (`Tools/SceneFactsDump`) captures live scene objects in `facts.jsonl.gz` with `Run-SceneFacts.ps1`. Compare captures with `Join-Presence.ps1`.
  - Use PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - Match captures from the same map, game build, and offline scene. Renderer visibility alone can't confirm the GPU drew an object.
- **TerrainHeightReadout** (`Tools/TerrainHeightReadout`) opens a read-only window with `F10`. It reads terrain height at map points **A** and **B** or at the cursor.
  - Wait for `Terrain updated` on **Changes** before reading. The raycast ignores buildings and reports `no built terrain tile` when the game hasn't built the tile.
- **VisualPartsViewer** (`Tools/VisualPartsViewer`) opens a Map Editor window with `Ctrl+F7`. Use it to inspect and temporarily hide renderers.
  - Click **Inspect** to list renderers at a hierarchy path, including inactive children. The viewer lists external construction targets separately and shows bounds in Unity world space. Click **Hide** or **Hide group** to hide renderers. Click **Restore all**, close the window, inspect another path, or unload the map to show them again. The viewer writes no files.
- **PerformanceProbe** (`Tools/PerformanceProbe`) measures frame timing, watch and handler latency, geometry, audio, and UI metrics through `Request-*.ps1`.
  - `Request-FlightCheck.ps1` uses CameraHelper to fly a recorded route and report frame times per second. A timed window also reports time spent in the patcher and Unity UI rebuilds per frame.
  - A timed window patches product methods with Harmony. `Targets/ProbeTargets.cs` selects public core methods at compile time. `Targets/NamedTargets.cs` names internal and private methods by declaring type, method name, and exact signature: static or instance, generic arity, return type, and each parameter's type and passing mode (`ref`, `out`, or `in`). Types are written as full CLR names, prefixed with their defining assembly, such as `[Railroader]UI.Builder.UIPanel`. A framework type has no prefix, so one signature holds on Mono and on .NET. A framework assembly is named `mscorlib`, `netstandard`, `System`, or `System.*` and is signed with a Microsoft or .NET Foundation public key. Every probe build, an incremental one included, then runs `Tools/ProbeTargetCheck`. It loads the compiled probe with the built patcher and core assemblies and resolves every product target, typed and named. The build fails when a target doesn't resolve to exactly one method.
  - A missing required target disables the probe. A missing optional target appears in `missingOptionalTargets` of the runtime identity. For an iterator, the probe times each `MoveNext` call, including the last one. `CanvasUpdateRegistry.PerformUpdate` counts the Unity UI rebuilds of every canvas apart from the patcher's own calls.
  - Methods that run once per candidate, ground point, or marker in every frame stay untimed, because timing thousands of calls a frame slows the frames it measures. `OverlayCanvas.LateUpdate` covers the world overlay drawing plus the canvas's own end-of-frame work.
- **AudioCapture** (`Tools/AudioCapture`) records game audio with `Request-AudioCapture.ps1`. Use `Analyze-AudioCapture.ps1` to summarize a capture.
- **CameraHelper** (`Tools/CameraHelper`) uses `Request-Camera.ps1` to put the camera at repeatable positions for automated tests.
  - A `route` request flies timed views by setting the view each frame (`set`) or using the game's own camera movement input (`input`).
