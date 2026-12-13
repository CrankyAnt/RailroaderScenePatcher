<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

Helper mods and scripts under `Tools/` support testing and profiling. [Use the development tools](use-test-tools.md) explains how to install them. Keys in parentheses toggle a window.

## Helper mods

- **NativeObservation** records patcher traces and live culling, collider, crossing, and inventory state.
  - The crossing readout avoids `TrackSpan.Length` so it can't populate a stale route cache.
- **SceneFaultSwitch** (`F9`) arms one-shot mutation and persistent read faults.
  - It needs a patcher built with `-p:SceneFaults=true`, with output under `faults/`.
  - Mutations before a fault change live game state. Writes from **Recheck** can also trigger `between-addition-steps`.
- **SceneFactsDump** captures live scene objects in `facts.jsonl.gz` with `Run-SceneFacts.ps1`. Compare captures with `Join-Presence.ps1`.
  - Use PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - Compare only captures of one map, game build, and offline scene.
  - `WorldTransformer.OnEnable` resets the origin offset before it sets `_checkCoroutine`, so the dump trusts the offset only after that.
- **TerrainHeightReadout** (`F10`) reads terrain height at map points **A** and **B** or at the cursor.
  - Wait for `Terrain updated` on **Changes** first. It samples only built terrain tiles.
- **VisualPartsViewer** (`Ctrl+F7`, Map Editor only) lists renderers below a hierarchy path, with bounds in map coordinates.
- **PerformanceProbe** measures frame timing, latency, geometry, audio, and UI metrics through `Request-*.ps1`.
  - `Request-FlightCheck.ps1` reports frame times along a recorded CameraHelper route.
  - Each probe build runs `Tools/ProbeTargetCheck`, which fails unless every patcher target resolves to exactly one method.
- **AudioCapture** records game audio with `Request-AudioCapture.ps1`.
- **CameraHelper** puts the camera at repeatable positions with `Request-Camera.ps1`.
  - A `route` request flies timed views by setting the view (`set`) or through movement input (`input`).
  - The game overwrites its movement input in `Update`, so `input` writes it in `LateUpdate`.
