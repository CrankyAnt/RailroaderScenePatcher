<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader and Unity behavior

## Lifecycle, multiplayer, and saving

- `ApplyNewGameSetup` and `InitializeDefaultSpawnIfNeeded` run before `OnWorldLoad`. `CompanyModeSetup.Setup` follows.
- If `TrainController.CanPlaceAt` fails in `CompanyModeSetup.Setup`, the game skips remaining car placements, track conditions, and industry storage.
- `RestoreNotifier` calls `OnEnableWithProperties` before `OnWorldLoad`. `_ReturnToMainMenu` destroys map objects before `OnWorldUnload`.
- During a map change, Unity can call `OnDestroy` after the next host constructs.
- `Object.Destroy` takes effect at the end of the frame, so the destroyed object still compares unequal to `null` until then.
- A repeated load of the same map can keep its scene objects.
- `ModAssemblyManager` creates entry points again in the same `AppDomain` and reuses cached assemblies. Restart Railroader after replacing a DLL.
- Each peer applies its own scene patch files and evaluates `GradeCrossingController.circuitSets` locally. The patcher sends no network data.
- `OpenServer` and `CloseServer` fire only `HostingStateDidChange`.
- The editor opens `rr/editor-default-map` with `Patch` layers. Gameplay omits them. Clicking **Save** writes terrain before `MapEditor.Save`.
- `MapEditor.Save` omits `DontSave` objects, runtime spans, and `circuitSets`. Game saves omit mask terrain.
- The Map Editor rebuilds its title and **Save** button before `UndoManager.DidChange` handlers run, also after Undo and Redo.
- `UndoManager` keeps 50 levels and stalls if an operation throws. `IntegerLoopingPlayer.OnDisable` destroys clips the player owns.
- `IntegerLoopingPlayer.PrepareSources` sets a minimum distance of 5 and a maximum distance of 200. `IAudioSource` has setters only for these distances.
- `GradeCrossingController` culls mast models by distance, which also silences an audio source under a mast model.
- An exception from a Harmony prefix skips the game's method and reaches its caller. The prefixes of `NewGameStartHook`, `NativeRepairHooks` and `DeferredRestores` catch their own failures so the game's method still runs. The Map Editor save prefix doesn't: an exception from `BeginSave` stops the native write.

## Scene, track, and UI behavior

- The game shifts origin targets with float precision. Other objects keep their scene coordinates.
- `Graph.RemoveNamedLocation` and `RemoveSpan` delete globally by ID. `TrackConstructionScenery.UpdateVisibility` throws if a segment is missing, and `OnEnableWithProperties` reads `segmentIds` at once. `TrackConstructionScenery.OnDisable` doesn't call `GameBehaviour.OnDisable`.
- `TrackSpan` caches routes until invalidated. `TrackSpan.GetPoints` returns map coordinates from the lower to the upper end. `FindRoute` accepts at least two steps. Active setups read inactive markers.
- The game's span route search has no train length, so it passes a switch between any two segments. The check is `Searcher._mustClearSwitches`. In a live session at Allen, the search returned a route that turns back at a switch from one branch onto the other. `GetCarsOnSpan` walks the first segment away from its lower end and continues through the far node while the next segment is on the route.
- `MilePost.Origin` caches the first `FindObjectsByType` hit per prefix in `_originMilePosts`. A lookup that finds no origin caches that miss. A prefix nobody has looked up has no entry.
- A 3D text object creates its text mesh on its first wake. Its rendered text is null until then. The milepost model comparison leaves text meshes out, because the first activation of a post would otherwise look like a model change. `TextSynchronizer` copies a stored string, so following track changes does not change the text.
- A track marker warning uses the marker ID as its deduplication key, so markers that share an ID share one warning.
- `GameInput` tooltips hit only the `UI` layer. Native builders leave rows and disclosures on `Default`.
- `IsMouseOverUI` blocks clicks, pan, and rotation. Strategy zoom checks `IsMouseOverGameWindow` instead.
- `MapEditorController` and `ObjectPicker` call `ClaimPrimaryPress` in `Update`; earlier hooks resolve in `LateUpdate`.
- `MapEditorController.HandleMouseInput` routes reserved tools and visible gizmo handles; `PickAt` handles ordinary selection. `ObjectPicker` can activate a world object before it falls back to the track context menu.
- `EventSystem` hover state includes only canvases with a raycaster. The patcher's world label overlay has no raycaster, so the game's hover check misses it from the first frame; `WorldInputHooks` adds it to `GameInput.IsMouseOverUI`. A `TransformGizmo` clears hover and pointer ownership in its own `Update` while `Visible` is false, and its handle length scales with camera depth.
- `Window` requires `windowPrefab` fields and stays in `WindowManager` after closing. `ScrollRectSettingsApplicator` runs only in `Start`.
- Keep editor window bounds out of `PlayerPrefs` because normal play uses the same preferences.
- Static batches hide per-part bounds: a batched renderer's `MeshFilter.sharedMesh` is the whole combined mesh. The batch root is the internal `Renderer.staticBatchRootTransform`. Cullers hide and show objects by distance.
- `Renderer.bounds` is empty while a renderer is culled or disabled, and `Collider.bounds` is empty while its object is inactive. Both follow the patcher's moves; mesh bounds and collider shapes don't.
- `SimpleCuller.Update` doesn't run while the object is culled, so a move doesn't reach its culling sphere. Notify the culler of the transform change directly.
- Enabling a board registers its culling sphere and `CircleMapMask` modifiers at its placement. Disabling releases them. A transform-only move leaves both at the old placement until the culler is notified and the mask is rebuilt.
- The game builds each invalidated loaded terrain tile asynchronously and raises the tile's bounds when it is built. A mask change invalidates loaded tiles at both its old and its new bounds.
- `BulkScenery.Rebuild` on a pile builds a new collider mesh and doesn't destroy the old one. Destroy the replaced mesh after the rebuild.
- IMGUI and `GL` calls in `OnGUI` draw over every canvas. Railroader uses URP, which never calls `OnPostRender`.
- The game switches objects from progression controllers and map features. `UpdateObjectStates` walks a controller's object list, and `UpdateFeatureForUnlocked` walks a map feature's array. In Railroader 0.6.3, the Cochran controller at `World/Large Scenery/Cochran` lists the Cochran flagstop station group and the Cochran station map icon. The signals map feature lists the track markers Sign Begin CTC Andrews and Sign Begin CTC Sylva.
- In Railroader 0.6.3, the `World/Map Labels/Station Icons` holder holds one object per station. Each object has a `UI.Map.MapIcon`, an image, and a box collider. Map labels stand beside the holder.
- In Railroader 0.6.3, Bryson Bridge 1 has a renderer culler and its construction controller on its root, above its abutments and steel. The abutments and the steel each have their own collider, and the construction controller switches both. The Almond Bridge top object under `World/Large Scenery` has a simple culler of 200 m and a construction controller, which switches its abutments and steel. Plate Girder Bridge has a box collider, five panels, and two end sections.
- Road bridges carry a renderer culler and a rectangle mask on the root, above a deck and two abutments. The deck and each abutment have a collider. In Railroader 0.6.3, the level5 scene has 14 road bridge roots.
- In a joint session on 2026-12-07, the Bryson Appalachian Hardwoods lamps moved and stayed lit with the patcher.
- In a live session, a Numeric placement write to a same-named speed sign threw a `NullReferenceException` in the game before it changed anything. Writing the prior state back threw the same exception.

## Logging and Preferences conventions

- The mod logger hides `Debug` without `-logLevelDebug`. Double literal braces to escape them in Serilog templates.
- `MessageLog` copies rows to `Player.log`. Keep `NativeRows` out of `PatcherLog` to avoid duplicate lines.
- `MessageCollector.Shared` is null before `StateManager.Awake`.
- Mods share **Preferences > Mods** via AppDomain slot `ashenmare.preferences-mods.v1`.
