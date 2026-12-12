<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Mod packaging and extension contracts

## Packaging and build rules

- The mod package contains `RailroaderScenePatcher.dll`, `RailroaderScenePatcher.Core.dll`, `0Harmony.dll`, `Info.json`, and `Icons/SceneWrench.png`.
- Railroader provides `Newtonsoft.Json` at runtime (`<Private>false</Private>`).
- Each checkout builds under `%TEMP%/RailroaderScenePatcherBuild/<checkout-path-hash>`. Override the root with `-p:BuildArtifactsRoot=<abs-path>`.
- `sourceMap.mapId` names the scene target map. A new file defaults to the bottom map layer.

## Inventory exclusions

| Excluded kind | Reason |
| --- | --- |
| No physical presence | Cannot affect track (VFX, particles, and `DontSave` colliders excluded). |
| Systems, cameras, `MapLabel`, photo rig | Objects used by the engine, UI, or thumbnail generator. |
| Runtime (`DontSave`) and broken objects | Temporary output or map assets with no function. |
| CTC, signals, interlocking, `Signal` markers | Railroader owns signaling and interlocking. |
| `MapObjectActivation`, turntables, ops spans | The native map editor owns the map and operations data. |
| Unclaimed `Crossing`, `Flare`, `PassengerStop` | Flares exist only while the game runs. Crossing pads own crossing markers. |
| Unused starter markers, duplicate siblings | The game reads only active setups. Duplicate siblings share a path. |
| LOD levels, culler wrappers, driven transforms | These objects belong to a larger object or animate every frame. |

## Extension contracts

- `IInspectionScene` implementations must stay read-only and preserve `HideFlags.DontSave` and runtime-component exclusions.
- Normal sessions (load, edit, save) must emit zero player-mode log lines.
- Keep absolute filesystem paths out of `Player.log` because players share it publicly.
- Keep `Attempt trace: ` and its JSON payload unchanged. `Tools/NativeObservation` parses trace lines from `Application.logMessageReceived`.
- Keep feature logic out of per-frame UI snapshots. Avoid synchronous whole-scene scans in UI ticks.
