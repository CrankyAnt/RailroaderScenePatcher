<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Mod packaging and extension contracts

## Packaging and build rules

- Shipped mod files: `RailroaderScenePatcher.dll`, `RailroaderScenePatcher.Core.dll`, `0Harmony.dll`, `Info.json`, and `Icons/SceneWrench.png`.
- Railroader provides `Newtonsoft.Json` at runtime (`<Private>false</Private>`).
- Build outputs default to `%TEMP%/RailroaderScenePatcherBuild`; override with `-p:BuildArtifactsRoot=<abs-path>`.
- `sourceMap.mapId` names a non-`Patch` map layer (defaulting to the base layer).

## Out-of-inventory scope exclusions

| Excluded kind | Reason |
| --- | --- |
| No physical presence | Cannot affect track (VFX, particles, and `DontSave` colliders excluded). |
| Systems, cameras, `MapLabel`, photo rig | Engine, UI, or thumbnail helpers, not editable scene objects. |
| Runtime (`DontSave`) and broken objects | Ephemeral output or non-functional map assets. |
| CTC, signals, interlocking, `Signal` markers | Outside patcher operation scope. |
| `MapObjectActivation`, turntables, ops spans | Native map or operations data owned by Map Editor. |
| Unclaimed `Crossing`, `Flare`, `PassengerStop` | Flares are runtime-only; crossing pads own crossing markers. |
| Unused starter markers, duplicate siblings | Inactive setups are unread; duplicate paths are ambiguous. |
| LOD levels, culler wrappers, driven transforms | Part of parent unit or animated per frame. |

## Extension contracts

- `IInspectionScene` implementations must stay read-only and preserve `HideFlags.DontSave` and runtime-component exclusions.
- Normal sessions (load, edit, save) must emit zero player-mode log lines.
- Players share `Player.log` publicly; never emit absolute filesystem paths.
- Keep `Attempt trace: ` plus its JSON payload unchanged; `Tools/NativeObservation` parses it via `Application.logMessageReceived`.
- Keep feature logic out of per-frame UI snapshots; never run synchronous whole-scene scans inside UI ticks.
- Verify UI layout, hit targets, input routing, and reload behavior in live Railroader runs.
