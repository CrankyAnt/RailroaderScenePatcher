<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader and Unity behavior

## Lifecycle, multiplayer, and saving

- Startup: `ApplyNewGameSetup` and `InitializeDefaultSpawnIfNeeded` run before `OnWorldLoad`, then `CompanyModeSetup.Setup`.
- Failed `TrainController.CanPlaceAt` in `CompanyModeSetup.Setup` aborts remaining placements, track conditions, and industry storage.
- `RestoreNotifier` calls `OnEnableWithProperties` before `OnWorldLoad`; `_ReturnToMainMenu` destroys map objects before `OnWorldUnload`.
- On map changes, Unity `OnDestroy` can run after the next host constructs.
- `ModAssemblyManager` re-instantiates entry points in one `AppDomain` but caches assemblies; changed DLLs need restart.
- Patcher sends no network data; peers apply files and evaluate `GradeCrossingController.circuitSets` locally.
- `OpenServer` and `CloseServer` fire `HostingStateDidChange`, not world callbacks.
- Editor opens `rr/editor-default-map` with `Patch` layers; gameplay omits them. Save clicks write terrain before `MapEditor.Save`.
- `MapEditor.Save` omits `DontSave` objects, runtime spans, and `circuitSets`; game saves omit mask terrain.
- `UndoManager` prunes at 50 levels and stalls on throw; `IntegerLoopingPlayer.OnDisable` destroys owned clips.

## Scene, track, and UI quirks

- Origin targets shift in float precision; non-origin holders keep raw scene coordinates.
- `Graph.RemoveNamedLocation`/`RemoveSpan` delete by ID globally; `TrackConstructionScenery.UpdateVisibility` crashes on missing segments.
- `TrackSpan` caches routes until invalidated; `FindRoute` accepts >=2 steps; active setups read inactive markers.
- `MilePost.Origin` caches the first `FindObjectsByType` hit per prefix.
- `GameInput` tooltips hit only `UI`; native builders leave rows and disclosures on `Default`.
- `IsMouseOverUI` blocks clicks/pan/rotate; Strategy zoom checks `IsMouseOverGameWindow`, ignoring `IsMouseOverUI`.
- `MapEditorController` and `ObjectPicker` call `ClaimPrimaryPress` in `Update`; earlier hooks resolve in `LateUpdate`.
- `Window` needs `windowPrefab` fields and stays in `WindowManager` on close; `ScrollRectSettingsApplicator` runs only in `Start`.
- Never store UI bounds in `PlayerPrefs` (shared with normal play).
- Static batches hide per-part bounds; cullers toggle visibility by distance.
- IMGUI and `GL` calls in `OnGUI` paint over every canvas; the game renders with URP, so `OnPostRender` never runs.

## Logging and Preferences conventions

- Mod logger hides `Debug` without `-logLevelDebug` and parses Serilog templates (double literal braces).
- `MessageLog` mirrors rows to `Player.log`; never duplicate `NativeRows` via `PatcherLog`.
- `MessageCollector.Shared` is null before `StateManager.Awake`.
- Mods share **Preferences > Mods** via AppDomain slot `ashenmare.preferences-mods.v1`.
