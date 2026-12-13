<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

Helper mods and scripts under `Tools/` support testing and profiling. [Use the development tools](use-test-tools.md) explains how to install them. Keys in parentheses toggle a window.

## Helper mods

- **NativeObservation** records patcher traces and live culling, collider, crossing, and inventory state.
  - Keep the crossing readout off `TrackSpan.Length`, whose [cache goes stale](railroader.md#track-and-crossings).
- **SceneFaultSwitch** (`F9`) arms one-shot mutation and persistent read faults.
  - It needs a patcher built with `-p:SceneFaults=true`, with output under `faults/`.
  - Mutations before a fault change live game state.
  - Writes from **Recheck** can also trigger `between-addition-steps`.
- **SceneFactsDump** captures live scene objects in `facts.jsonl.gz` with `Run-SceneFacts.ps1`.
  - Use PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - Compare captures of one map, game build, and offline scene with `Join-Presence.ps1`.
- **TerrainHeightReadout** (`F10`) reads terrain height at map points **A** and **B** or at the cursor.
  - Wait for `Terrain updated` on **Changes** before reading.
  - It samples only built terrain tiles.
- **VisualPartsViewer** (`Ctrl+F7`, Map Editor only) lists renderers below a hierarchy path, with bounds in map coordinates.
- **PerformanceProbe** measures frame timing, latency, geometry, audio, and UI metrics through `Request-*.ps1`.
  - `Request-FlightCheck.ps1` reports frame times along a recorded CameraHelper route.
  - Each probe build runs `Tools/ProbeTargetCheck`, which fails unless every patcher target resolves to exactly one method.
- **AudioCapture** records game audio with `Request-AudioCapture.ps1`.
- **CameraHelper** puts the camera at repeatable positions with `Request-Camera.ps1`.
  - A `route` request flies timed views by setting the view (`set`) or through movement input (`input`).
  - `input` writes in `LateUpdate`, after the game [resets its movement input](railroader.md#input-ui-and-logging).
