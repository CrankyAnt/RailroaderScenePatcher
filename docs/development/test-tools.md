<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Development tools

Testing and profiling helpers under `Tools/`; keys in parentheses toggle a window. Build against `GameManaged` with `-p:BuildArtifactsRoot`; install only in a separate test home.

## Helper mods

- **NativeObservation** (`F11`) records patcher traces and live culling, collider, crossing and inventory state.
  - Keep `Attempt trace: ` and its JSON payload unchanged; NativeObservation parses them from `Application.logMessageReceived`.
  - `F4` writes a pointer readout.
  - Its crossing readout avoids `TrackSpan.Length`, whose cache goes stale.
- **SceneFaultSwitch** (`F9`) arms one-shot mutation and persistent read faults.
  - Needs a `-p:SceneFaults=true` patcher build, output under `faults/`.
  - Mutations before a fault change live state; **Recheck** can trip `between-addition-steps`.
- **SceneFactsDump** captures scene objects to `facts.jsonl.gz` via `Run-SceneFacts.ps1`.
  - Needs PowerShell 7.5+, `py -3.13` and a disposable GameTest home.
- **TerrainHeightReadout** (`F10`) reads terrain height at points **A**, **B** or the cursor.
  - Wait for `Terrain updated` on **Changes**; only built tiles sample.
- **VisualPartsViewer** (`Ctrl+F7`, Map Editor) lists renderers below a path, bounds in map coordinates.
- **PerformanceProbe** measures frame, latency, geometry, audio and UI metrics via `Request-*.ps1`.
- **AudioCapture** records game audio via `Request-AudioCapture.ps1`.
- **CameraHelper** (`F8`) sets repeatable camera positions and timed `route` flights via `Request-Camera.ps1`.
  - `input` writes in `LateUpdate`; the game resets movement input each `Update`.

## Shared support

- **GameTestRuns** finds the `Runs` folder for every `Request-*.ps1` from `-RunsRoot` or `GAMETEST_DATAROOT`.
- **ProbeTargetCheck** fails a PerformanceProbe build unless every patcher target resolves to one method.
