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

- **NativeObservation** (`Tools/NativeObservation`): records patcher `Attempt trace:` events and live culling, collider, crossing, animation, and inventory readouts to `Evidence/<loadId>/observations.jsonl` and `culling/readout.jsonl`.
  - Use to verify load-order execution, retry blocking, or live object state; requires patcher debug logging on (`crankyant/fixed-placement-fixture-map` for snapshots/replay/focus).
  - Parses `Attempt trace: ` live via `Application.logMessageReceived`; crossing readout avoids `TrackSpan.Length` to prevent building stale route caches.
- **SceneFaultSwitch** (`Tools/SceneFaultSwitch`): arms one-shot mutation faults (`after-mutation`, `during-restoration`, `between-addition-steps`) and persistent read faults (`unreadable-group`, `unreadable-parts`).
  - Requires patcher built with `-p:SceneFaults=true` (`SCENE_PATCHER_FAULTS`, outputs under `faults/`); toggle window with `F9`.
  - Injected mutations leave real native state; **Recheck** coverage writes also trigger `between-addition-steps`.
- **SceneFactsDump** (`Tools/SceneFactsDump`): surveys live scene objects into `facts.jsonl.gz` via `Run-SceneFacts.ps1` and compares captures with `Join-Presence.ps1`.
  - Needs PowerShell 7.5+, `py -3.13`, and a disposable GameTest home.
  - Matches are scoped to one map/build/offline scene; renderer visibility does not prove GPU draw.
- **TerrainHeightReadout** (`Tools/TerrainHeightReadout`): read-only `F10` window sampling map-coordinate terrain height at points **A**/**B** or cursor.
  - Wait for **Changes** `Terrain updated` before reading; raycast ignores buildings and reports `no built terrain tile` when unbuilt.
- **VisualPartsViewer** (`Tools/VisualPartsViewer`): `Ctrl+F7` opens a Map Editor window to inspect and temporarily hide renderers.
  - Copy `Info.json` and `VisualPartsViewer.dll` from the build output into a `VisualPartsViewer` folder under the test home's `Mods` directory. Enable DLL mods in the test profile.
  - In the Map Editor, open the window, enter the full hierarchy path, and click **Inspect**. For Ela, use `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge` and then `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge Scenery`.
  - Use **Hide** or **Hide group** to see what disappears. The list includes inactive children, and shows external construction targets separately. Bounds are Unity world-space measurements. **Restore all**, closing the window, inspecting another path, or unloading the map restores the viewer's overrides. The tool writes no files.
- **PerformanceProbe** (`Tools/PerformanceProbe`): measures frame timing, watch/handler latency, geometry, audio, and UI metrics via `Request-*.ps1`.
  - `Request-FlightCheck.ps1` flies a recorded camera route through CameraHelper and reports frame times per second; a timed window adds the time spent in the product and in Unity UI rebuilds per frame.
- **AudioCapture** (`Tools/AudioCapture`): captures game audio waveforms via `Request-AudioCapture.ps1` and summarizes with `Analyze-AudioCapture.ps1`.
- **CameraHelper** (`Tools/CameraHelper`): positions the game camera reproducibly for automated journeys via `Request-Camera.ps1`.
  - The `route` request flies timed views either by setting the view each frame (`set`) or through the game's own camera movement input (`input`).
