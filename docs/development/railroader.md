<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader game behavior

Railroader 0.6.3 behavior the patcher depends on.

## Lifecycle and saving

- `ApplyNewGameSetup` sets a new game's spawn before `OnWorldLoad`.
- `TrackConstructionScenery` resolves `segmentIds` once, in `OnEnableWithProperties` before `OnWorldLoad`.
- `JumpTo` snaps to `_targetHeight` above ground; a miss keeps the requested height.
- `IsEditTarget` is true only after `RelaunchEditorWithMap`, never from the main menu.
- Map Editor **Save** writes terrain first; a terrain failure skips the map.
- `MapEditorController` refreshes title and **Save** on `UndoManager.DidChange`, Undo and Redo included.
- A throwing undo action blocks `UndoManager` until `RemoveAllActions`.
- Pause-menu **Quit** and the editor menu leave the Map Editor through `GlobalGameManager.ReturnToMainMenu`, skipping `ConfirmExitEditor` and `MapEditor.IsDirty`.
- Joining another railroad (`LeaveAndJoin`) and `TryLoadSave` call the private `_ReturnToMainMenu` directly; error returns and client disconnects call `ReturnToMainMenu` without user intent.
- A mod pack reload calls `OnModUnload` and `OnModLoad` again on the same loaded assembly, so its static fields survive.

## Track and crossings

- `TrackMarker.OnEnable` registers only a resolved location, replacing that ID's segment entry.
- `TryGetLocationFromGamePoint` skips segments in disabled track groups.
- Only the Map Editor's `TrackAnchorReposer` reapplies `TrackRelativePosition` after node changes.
- Track edits never clear the `TrackSpan.Length` points cache.
- `MapEditor.Save` writes no `circuitSets`.
- `CurveMeshBuilderBase.Generate` destroys every `meshContainer` child, scene-saved ones too.
- `TrackCurveMeshBuilder` regenerates on culling events while rendererless and visible or within band 1.
- `IntegerLoopingPlayer.OnDisable` destroys its owned split clips.
- `GradeCrossingController` configures its bell after async audio load, overwriting an earlier `Configure`.
- A copied `globalObjectId` takes the source's state record; disabling the copy unregisters it.

## Scenery and terrain

- A culled `SimpleCuller` deactivates its own object, so its `Update` stops following moves.
- `RendererCuller.Awake` disables only enabled renderers, hiding them from nested cullers.
- Touching `CullingManager` after `MapWillUnloadEvent` recreates the destroyed managers.
- `RendererCuller` and `CircleMapMask` keep their enable-time position and ignore moves.
- `PropInstance` loads its model within band 2 or while occupied, its root `DontSave`.
- `Pile.RebuildCollider` destroys the old collider object, never its generated mesh.
- `NightLightController.Awake` records the current light intensity as full brightness.
- `WorldTransformer` shifts every `WorldTransformerTarget`, so nested targets move twice.

## Input, UI, and logging

- `ObjectPicker` claims the primary press during gizmo hover or drag; `MapEditorController` claims only presses it handles.
- Wheel zoom checks screen bounds, then `WindowManager.HitTest` outside photo mode.
- A Map Editor relaunch destroys windows parented to the old `WindowManager`.
- A `UIPanel` rebuild keeps the old children in the container, before the new ones, until the end of the frame.
- `LazyScrollList` creates ten rows up front and more only when its pool is empty. It never removes or reorders them, and reuse rewrites a row's text, title, and colors.
- UI tooltips need `UI`-layer hits; native UI builders leave rows on `Default`.
- Mod logger `Debug` lines need the game flag `-logLevelDebug`.
- `MessageLog` rows also reach `Player.log`, except `RelayDiagnosticLog.Collect` rows.
