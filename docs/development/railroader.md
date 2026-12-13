<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader game behavior

Closed-source Railroader 0.6.3 behavior that the patcher depends on.

## Lifecycle and saving

- `StateManager.ApplyNewGameSetup` sets a new game's default spawn before mods receive `OnWorldLoad`.
- `RestoreNotifier` runs `OnEnableWithProperties` before `OnWorldLoad`, and `TrackConstructionScenery` resolves its `segmentIds` there once.
- `ModAssemblyManager` reuses a cached mod assembly on reload, so static state survives.
- `StrategyCameraController.JumpTo` replaces the requested height with the ground height below it.
- `ActiveMapDefinition.IsEditTarget` is true only after `RelaunchEditorWithMap`, never in an Editor opened from the main menu.
- Gameplay applies the selected `Patch` maps, while the Map Editor loads an edited patch with only its target and listed patches.
- Map Editor **Save** writes terrain tiles first, and a terrain failure skips the map write.
- `MapEditorController` refreshes the title and **Save** on `UndoManager.DidChange`, also after Undo and Redo.
- A throwing undo or redo action leaves `UndoManager` stuck until `RemoveAllActions`.

## Track and crossings

- `TrackMarker.OnEnable` registers its ID only when its location resolves, replacing that ID's entry on the segment.
- `Graph.TryGetLocationFromGamePoint` skips segments in disabled track groups.
- Only the Map Editor's `TrackAnchorReposer` reapplies `TrackRelativePosition` after a track node changes.
- `TrackSpan` registers a nonempty ID in `OnEnable` and removes that ID in `OnDisable`.
- `MapEditor.Save` writes no `circuitSets`.
- `CurveMeshBuilderBase.Generate` destroys every child of its `meshContainer`, scene-saved ones too.
- `TrackCurveMeshBuilder` generates once, when visible or in distance band 0 or 1, and ignores later marker moves.
- `GraphView.LocationByMoving` treats landing on a segment end as crossing it, so it throws `EndOfTrack` at a dead end.
- `GradeCrossingController` configures its bell when the async audio load finishes, overwriting an earlier `Configure`.
- A copy that keeps a `globalObjectId` takes over the source's state record, and disabling the copy unregisters the source.

## Scenery and terrain

- `SimpleCuller` deactivates its own object when culled, so its `Update` stops following moves.
- `RendererCuller.Awake` captures only enabled renderers and disables them, which hides them from a nested culler.
- Railroader destroys the culling managers on `MapWillUnloadEvent`, and any later `CullingManager` access recreates them.
- `RendererCuller` and `CircleMapMask` register at their position on enable and ignore later moves.
- `PropInstance` loads its model in distance band 2 or nearer, or while occupied, and marks its root `DontSave`.
- `Pile.RebuildCollider` destroys the old collider object but never its generated mesh.
- `MapMaskBase.ApplyModifiers` adds a heightmap modifier only when flattening, plus one per valid Biome or `MaskName` target.
- `NightLightController.Awake` records the light's intensity as full brightness.
- `WorldTransformer` shifts every `WorldTransformerTarget`, so a nested target moves twice.

## Input, UI, and logging

- `MapEditorController` and `ObjectPicker` call `ClaimPrimaryPress` in `Update`, and only for a press they handle.
- On a secondary click, `ObjectPicker` activates the pickable under the mouse, or shows `TrackContextMenu` when nothing was hit.
- `GameInput.IsMouseOverUI` counts only `UI`-layer hits and blocks strategy-camera pan and rotation.
- Strategy-camera zoom checks only `IsMouseOverGameWindow`, which tests `WindowManager.HitTest` window rectangles.
- A Map Editor relaunch destroys windows parented to the old `WindowManager` with the GameUI scene.
- Tooltips come only from `UI`-layer hits, and native UI builders leave rows and disclosures on `Default`.
- Railroader drops mod logger `Debug` lines unless the game runs with `-logLevelDebug`.
- `MessageLog` rows also go to `Player.log`, except Relay script rows.
