<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader game behavior

Applies to Railroader 0.6.3.

## Lifecycle and saving

- `ApplyNewGameSetup` sets the spawn before `OnWorldLoad`.
- `TrackConstructionScenery` resolves `segmentIds` once, in `OnEnableWithProperties` before `OnWorldLoad`.
- `TrackConstructionScenery` caches null for a missing segment ID, and `UpdateVisibility` then throws on it. The patcher therefore fills `_cachedSegments` with existing segments only.
- `JumpTo` snaps to `_targetHeight` above ground; a miss keeps the requested height.
- `IsEditTarget` is true only after `RelaunchEditorWithMap`, never from the main menu.
- Map Editor **Save** writes terrain first; terrain failure skips the map.
- `MapEditorController` refreshes title and **Save** on `UndoManager.DidChange`, Undo and Redo included.
- A throwing undo action blocks `UndoManager` until `RemoveAllActions`.
- Pause-menu **Quit** and the editor menu leave through `ReturnToMainMenu`, skipping `ConfirmExitEditor` and `MapEditor.IsDirty`.
- `LeaveAndJoin` and `TryLoadSave` call private `_ReturnToMainMenu`; errors and client disconnects call `ReturnToMainMenu` without user intent.
- A mod pack reload calls `OnModUnload` and `OnModLoad` on the same assembly; static fields survive.

## Track and crossings

- `TrackMarker.OnEnable` registers only a resolved location, replacing that ID's segment entry.
- For an unresolved location, `TrackMarker.OnEnable` only adds a warning to the **Log** window. `MessageLogWindow` opens on the next frame even if the warning is removed by then, so the check itself has to wait for the repair.
- `TryGetLocationFromGamePoint` skips segments in disabled track groups.
- Only the Map Editor's `TrackAnchorReposer` reapplies `TrackRelativePosition` after node changes.
- Track edits never clear the `TrackSpan.Length` points cache.
- `TrackDescriptorBuilder` draws the track of the graph view that it gets, so a switch with two legs in that view is plain track. For bumpers it ignores that view and asks `Graph.Current` and the whole graph.
- `TurntableModels.GroupEnabled` decides whether a turntable has a model. The model includes the pit.
- Enabling a track group raises no `OnConstructionStateChanged` for segments without build phases. `TrackSegment.ConstructionState` means nothing while `GroupEnabled` is false.
- The values of `TrackConstructionState` aren't in build order. `TrackMaintenanceProfile.constructionRequirements` is.
- `SetConstructionState` also overwrites a segment's wear and class. Completing it sets both for the target class; any other state clears them.
- `PopulateFromSnapshot` reapplies the state to enabled segments only. A segment outside the graph, or in a disabled track group, keeps its cached state, and an Undo that brings the segment back doesn't correct it.
- The track groups of a `TrackActivationMilestone` are enabled and complete from the start. The milestone changes only `Available`.
- `Progression.Advance` starts a milestone before it completes it. A `DeliveryMilestone` whose industry is missing from the map throws in between and stays in progress in the save.
- `NeighborTrackIsReachable` isn't saved. `TrackReachabilityManager` sets it again after loading and one frame after track changes.
- `MapEditor.Save` writes no `circuitSets`.
- `CurveMeshBuilderBase.Generate` destroys every `meshContainer` child, scene-saved ones too.
- `TrackCurveMeshBuilder` regenerates on culling events while rendererless and visible or within band 1. Past the end of its track that throws, and the objects after it miss their culling event. An empty `_renderers` array stops the rebuild; null doesn't.
- A crossing pad's own object stays with its crossing. Its planks follow the `TrackMarker`, so they can be far from that object.
- `IntegerLoopingPlayer.OnDisable` destroys its owned split clips.
- `GradeCrossingController` configures its bell after async audio load, overwriting an earlier `Configure`.
- A copied `globalObjectId` takes the source's state record; disabling the copy unregisters it.
- `MilePost` caches an arbitrary `origin` post per prefix.
- `GetCarsOnSpan` walks from `lower` away from `lower.end`; approach ETA runs to `lower`.

## Scenery and terrain

- A culled `SimpleCuller` deactivates its object, so `Update` stops following moves.
- `RendererCuller.Awake` disables only enabled renderers, hiding them from nested cullers.
- Touching `CullingManager` after `MapWillUnloadEvent` recreates destroyed managers.
- `RendererCuller` and `CircleMapMask` ignore moves after enabling.
- `MaskComponentBase.Rebuild` registers the terrain changes of a disabled mask too. The Map Editor calls it for every mask of an object that it moves. Only `OnDisable` removes them without a replacement, and a disabled mask doesn't receive it, so switching `enabled` on and off clears them.
- `PropInstance` loads its model within band 2 or while occupied, root `DontSave`.
- `Pile.RebuildCollider` destroys the old collider object, not its mesh.
- Within band 1, `Pile` and `LogPond` draw without renderers; only `Pile` adds a collider.
- `LanternController` and `NightLightController` keep writing `Light.enabled`, never `Light.color`.
- `NightLightController.Awake` records the current intensity as full brightness.
- `MapFeatureManager` checks the map object names of every feature on each load, unlocked or not, before `OnWorldLoad` runs. It checks a feature again when it switches. For a name that the map lacks it adds a warning to the **Log** window, which then opens even if the warning is removed. The check reads the loaded data, so an object deleted in the Map Editor gives no warning until the map is opened again.
- `MapObjectActivation` sets the root's activity from the map feature and, with a track anchor, the track group. A group is enabled when its milestone starts.
- The Map Editor destroys and spawns a native object under the same name for many edits. The game always appends a spawned map object as the last child of its root, and renames it in place. `MapObjectManager.Objects` keeps the loaded data there; `ObjectsEditor.Objects` holds the edited data.
- `MapObjectSpawner.SpawnOne` makes every Map Editor object, also after Undo or a folder change.
- `RiverBuilder` adds its mesh as child objects once the camera comes near; `RiverPath` changes the ground.
- Undo and Redo of a rename call `ObjectsEditor.Rename` again, with the names swapped, inside the running step.
- The Map Editor selects a native object by the screen distance to the place in its data, not by its colliders or model. **Save** writes native objects from that data, never from the scene.
- Unity updates `RectTransform.anchoredPosition` later in the frame after its position is set. An `Instantiate` before that copies the old value and puts the text at its old place. `ForceUpdateRectTransforms` updates it at once.
- `WorldTransformer` shifts every `WorldTransformerTarget`, so nested targets move twice.

## Input, UI, and logging

- `ObjectPicker` claims the primary press during gizmo hover or drag; `MapEditorController` claims only presses it handles.
- `MapEditorController` acts on the press. `ObjectPicker` acts on the release, in the next physics step, so a click can reach it after the state that the press saw has ended.
- `ObjectPicker` opens the track menu and activates station click spots. The terrain tools read the mouse outside `MapEditorController.HandleMouseInput`.
- Wheel zoom checks screen bounds, then `WindowManager.HitTest` outside photo mode.
- A Map Editor relaunch destroys windows under the old `WindowManager`.
- A `UIPanel` rebuild keeps old children, before the new ones, until the frame ends.
- `LazyScrollList` starts with ten rows, grows only when its pool is empty, never removes or reorders rows; reuse rewrites text, title, and colors.
- `OutlineRowCell` leaves 24 px of a row's width around its text at the top level, and 18 px more for each level below it. The text ends in an ellipsis where it doesn't fit.
- `EscapeHandler.Unregister` pops the top handler of its priority, whoever registered it.
- `TabView.UpdateToggleSorting` reorders the sibling toggles at every tab selection.
- UI tooltips need `UI`-layer hits; native UI builders leave rows on `Default`.
- The blocker behind an open `DropdownMenu` closes it on a click but isn't on the `UI` layer. `GameInput.IsMouseOverUI` misses it, so the same click also reaches `MapEditorController`.
- `DropdownMenu.Configure` on an open menu drops its height limit. `DropdownMenuItem.Configure` on one row keeps the menu open and in place, but moves the texts of a row with an icon 3 px to the right each time.
- Mod logger `Debug` lines need the flag `-logLevelDebug`.
- `MessageLog` rows also reach `Player.log`, except `RelayDiagnosticLog.Collect`.

## Railroader Mod Settings 0.5.0

- The value of a setting after its dependencies and conflicts comes only from the script module `modsettings`, in a script that runs in the scope of the mod.
- `modsettings` is missing while mods load, because Scene Patcher loads before Railroader Mod Settings. It is there while the map loads, before the setup of a new game, and in the Map Editor.
- `read` gives `false` for a blocked on/off setting and `disabledValue` for a blocked choice, and throws for a setting that it doesn't know. `has` gives `false` for that, and for every setting of a mod whose `ModSettings.json` was refused.

## RR Editor Tools 0.26.1

- It loads after the patcher, records the place of every object it knows, and then places its own edits.
- `ApplySerialized` places every object of a kind on each call, and puts an object without an edit back at its recorded place.
- An object that it puts back also gets the game's own track position again, so a sign can end up at another height than in the map. That position snaps to the terrain only where the game has loaded it, so the height also depends on where the camera is.
- It records and writes places in map coordinates. When a group has moved since then, putting back its parts, such as crossbucks, leaves them at their old place.
- While its gizmo is open, `PoleGizmoEditor` moves the object itself. The place becomes an edit only when the modder applies it.
- The `Map.json` of a mod on top holds only what differs from the layers below, so a section there can lack `Version`.
- It edits the composed list of a kind. So a restore in the edited mod also removes an edit that comes from an underlying mod, and leaves that mod's own file as it is.
- The private `ReplaceAndRegister` of its three stores writes and applies a list and registers the reverse, also inside an open Undo group. It checks neither the list before nor an open preview, and puts its list back when it fails. `Commit` opens a group of its own.
- In the world it selects only an active object. A building can also be selected from the list on its **Structures** page.
- **Restore hidden poles** shows every pole that it hides, not only the selected one.
- **Base scenery** keeps the objects that it removed in the map data under `rex.rrtools/removed-scenery-v1`. It switches each of them off again in every `LateUpdate`, so an object that the patcher enables stays hidden. For an object with a track marker it only turns off the renderers and colliders.
- The game merges that list per object across the map layers. When an object is taken out of it in the edited map, the game stores `null` for the object in the edited mod, which also ends a removal by an underlying mod.
- When a removal ends, it gives the object the activity from when it hid the object, so the patcher then sets the activity of its own modifications again.
- `StructureCatalog.StablePath` adds the scene's root objects with the same name once for every earlier sibling with another name.
