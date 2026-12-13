<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader game behavior

Railroader 0.6.3 behavior that the patcher depends on.

## Lifecycle and saving

- `StateManager.ApplyNewGameSetup` sets a new game's default spawn before mods receive `OnWorldLoad`.
- `RestoreNotifier` runs `OnEnableWithProperties` before `OnWorldLoad`, and `TrackConstructionScenery` resolves its `segmentIds` there once.
- `ModAssemblyManager` reuses a cached mod assembly on reload, keeping static state.
- `StrategyCameraController.JumpTo` snaps to `_targetHeight` above the ground, or keeps the requested height on a miss.
- `ActiveMapDefinition.IsEditTarget` is true only after `RelaunchEditorWithMap`, not in a main-menu Editor.
- Gameplay applies selected `Patch` maps, while the Map Editor loads an edited patch with only its target and listed patches.
- Map Editor **Save** writes terrain tiles first, and a terrain failure skips the map write.
- `MapEditorController` refreshes the title and **Save** on `UndoManager.DidChange`, also after Undo and Redo.
- A throwing undo or redo action leaves `UndoManager` stuck until `RemoveAllActions`.

## Track and crossings

- `TrackMarker.OnEnable` registers its ID only for a resolved location, replacing that ID's segment entry.
- `Graph.TryGetLocationFromGamePoint` skips segments in disabled track groups.
- Only the Map Editor's `TrackAnchorReposer` reapplies `TrackRelativePosition` after a track node changes.
- `TrackSpan` registers a nonempty ID in `OnEnable` and removes that ID in `OnDisable`.
- Track edits never clear the `TrackSpan.Length` points cache.
- `MapEditor.Save` writes no `circuitSets`.
- `CurveMeshBuilderBase.Generate` destroys all children of its `meshContainer`, scene-saved ones too.
- `TrackCurveMeshBuilder` generates on culling events while it has no renderers and is visible or within band 1.
- `GraphView.LocationByMoving` throws `EndOfTrack` on reaching a dead end, unless `Clamp` stops or `Unclamped` continues.
- `GradeCrossingController` plays its bell from a child at the controller's position.
- `IntegerLoopingPlayer.OnDisable` destroys the split clips it owns.
- `GradeCrossingController` configures its bell when its async audio load finishes, overwriting an earlier `Configure`.
- A copied `globalObjectId` takes over the source's state record, and disabling the copy unregisters it.

## Scenery and terrain

- `SimpleCuller` deactivates its own object when culled, so its `Update` stops following moves.
- `RendererCuller.Awake` captures and disables only enabled renderers, hiding them from a nested culler.
- `CullingManager` access after `MapWillUnloadEvent` recreates the managers that the unload destroyed.
- `RendererCuller` and `CircleMapMask` register at their enable-time position and ignore later moves.
- `PropInstance` loads its model within distance band 2 or while occupied, and marks its root `DontSave`.
- `Pile.RebuildCollider` destroys the old collider object but never its generated mesh.
- `MapMaskBase.ApplyModifiers` adds a heightmap modifier only when flattening, plus one per valid Biome or `MaskName` target.
- `NightLightController.Awake` records the light's intensity as full brightness.
- `WorldTransformer` shifts every `WorldTransformerTarget`, so a nested target moves twice.

## Input, UI, and logging

- `ObjectPicker` claims the primary press while a gizmo is hovered or dragged, `MapEditorController` only for presses it handles.
- A secondary click activates the pickable under the mouse, or else `TrackContextMenu.TryShow` opens over track only.
- `GameInput.IsMouseOverUI` counts `UI`-layer hits and UI Toolkit panel picks.
- The pointer over UI blocks new strategy-camera mouse drags, but not keyboard input or running drags.
- Strategy-camera wheel zoom checks screen bounds, then `WindowManager.HitTest` outside photo mode.
- `StrategyCameraController.Update` overwrites its movement input every frame.
- A hidden `TransformGizmo` releases hover and pointer ownership.
- A Map Editor relaunch destroys windows parented to the old `WindowManager`.
- `WindowManager.CreateWindowWithComponent` restores and saves window layout, and instantiating `windowPrefab` doesn't.
- UI tooltips need `UI`-layer hits, but native UI builders leave rows and disclosures on `Default`.
- Railroader drops mod logger `Debug` lines unless the game runs with `-logLevelDebug`.
- `MessageLog` rows also go to `Player.log`, except rows from `RelayDiagnosticLog.Collect`.
