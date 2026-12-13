<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Lifecycle and saving

Railroader, Unity, and Harmony behavior that the load, reload, and save code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`, and `Tools/` starts at the repository root.

## World load and reload

- `ApplyNewGameSetup` places a new game's spawn before `OnWorldLoad` runs. Spawn point changes apply in a prefix on it (`Railroader/NewGameStartHook.cs:19`).
- `RestoreNotifier` calls `OnEnableWithProperties` before `OnWorldLoad`, and `TrackConstructionScenery` reads its `segmentIds` there at once. `DeferredRestores` defers such a restore only when a saved segment ID doesn't resolve and the patch's applied setting resolves fully. That setting is the last attached, nonempty one that matches the saved IDs or resolves fully. It hands the restore back after the patch files apply (`Core/Runtime/DeferredRestores.cs:44`, `:50`, `Railroader/DeferredRestores.cs:69`).
- During a map change, Unity can destroy the old host after the next one has started. Shared hooks and flags count or check their owner, so a late release drops only its own share (`Railroader/WorldInputHooks.cs:57`, `Core/Runtime/LocalWorldBinding.cs:75`).
- `ModAssemblyManager` creates entry points again in the same `AppDomain` and reuses cached assemblies, so static state survives a mod reload. `Unload` removes every hook and resets shared state (`Session/PatcherLifecycle.cs:129`).
- `AppDomain` data lasts for the whole process. The reload return stores only a JSON string there, never a mod or game type (`Core/Runtime/ReloadReturn.cs:35`).
- Native terrain loading sets the camera's ground height after a reload, so the reload return compares only the horizontal position (`Core/Runtime/ReloadReturn.cs:63`).
- Map definitions are transient while a session tears down. Check `IsMapEditor` before reading the active map ID (`Session/MapEditorReload.cs:125`).

## Map Editor and saving

- The Map Editor opens `rr/editor-default-map` with its `Patch` layers, and gameplay leaves them out. The patcher finds patch layers by their role (`Railroader/ModScenePatchFiles.cs:45`, `Core/Runtime/PatchEngine.cs:386`).
- Clicking **Save** writes terrain first, and a terrain failure stops the map writes. The patcher's own save keeps that order (`Session/MapEditorReload.cs:84`, `:89`).
- The Map Editor refreshes its title and **Save** button in its own `UndoManager.DidChange` handler, which runs before the patcher's, also after Undo and Redo. The patcher refreshes them again after its own changes (`Session/Editing.cs:56`, `:111`).
- `UndoManager` stalls when an operation throws. The session then reports that the history can't be recovered (`Core/Editing/PatchEditing.cs:1875`).

## Harmony hooks

- An exception from a Harmony prefix skips the game's method and reaches its caller. The prefixes of `DeferredRestores` and `NewGameStartHook` catch their own failures so the game's method still runs (`Railroader/DeferredRestores.cs:57`, `Railroader/NewGameStartHook.cs:32`).
- The Map Editor save prefix is the exception. `BeginSave` throws to refuse a save, which stops the native write (`Railroader/MapEditorEditingHooks.cs:66`, `Core/Editing/PatchEditing.cs:1950`).
- A tool that runs without `0Harmony` keeps every HarmonyLib reference in one class, so its other types still load (`Tools/PerformanceProbe/PerformanceEntry.cs:48`).
