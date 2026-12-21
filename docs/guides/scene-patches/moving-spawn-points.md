<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move player spawn points

Move, rotate, disable, or restore a scene spawn point to change where players start, teleport, and arrive after rescue. For saving and undoing edits, see [edit placement in the native map editor](editing-placement-in-the-map-editor.md). For JSON fields, see the [spawn point reference](scene-patch-file-v1.md#spawn-point).

## Scene spawn points and native spawns

The base-game map has 22 scene spawn points under `World/POIs`. Each has a `Character.SpawnPoint` component and a name such as `Alarka` or `Bryson`. Find them in the outliner's **Spawn point** category.

If you're changing a native spawn from the `spawns` section of `Map.json`, use the native map editor's **Spawns** category. The base-game map declares no native spawns.

## What the game uses a spawn point for

On the **Object** tab, **Use in the game** shows how the game uses the inspected point. Use it to decide what to check in a test save.

- **New game** appears on an active point if it has the highest known priority and the game can start there without a start setup. When several active points share that priority, the start can use any of them. A point whose priority the patcher can't read may take precedence. If the map declares native spawns, the game starts at a native spawn. If the patcher can't read the native spawns, it reports that uncertainty.
- **Rescue**: the game moves a stuck player to the nearest active spawn point.
- **Teleport**: the `/tp` console command lists each active spawn point by its object name and takes the player there. If several active points have the same name, the command goes to the one with the highest priority. If several of them share that priority, any of these can win. The comparison ignores case by the rules of your system's language. The tab names the points that the command can go to as the outliner lists them, with their place if two of them have the same name.
- **Start setup** names each active setup that uses the point, by its identifier or, if it has none, its object name. A setup applied to a company with no cars and no balance yet uses its named point even if it is disabled. If the map also declares native spawns, the tab names the setup without predicting which spawn the game uses.

The game reads the point's position and rotation each time it uses it. In Railroader 0.6.3, `/tp alarka` went to the moved Alarka point. A new East Whittier company without native spawns began at the moved point named by its start setup. Removing the modification restored that company's start to the map's position.

The patcher applies spawn point modifications just before the game reads the starting point. If a modification depends on another modification or uses following placement, it waits for normal world-load application. The new game then starts at the point's position in the loaded map.

## Move a spawn point

1. Open **Scene Patcher**, click **Refresh**, and select the point under **Spawn point** in the outliner. On the **Object** tab, confirm that **Identity** shows `spawn-point-v1`. If an edit is unavailable, check the reason under **Supported edits**.
2. Click **Focus**. The point has no model. Look for its [helper marker](select-world-targets.md#helper-markers-for-invisible-objects), a standing figure around a square marker with a `+` at the pivot.
3. On the **Placement** tab, click **Numeric**, enter the position in map coordinates and the rotation in degrees, and click **Apply**. You can also drag the [transform gizmo](using-transform-gizmos.md).

The point and its helper marker move at once. Use **Save** to keep the edit, **Undo** or **Redo** to step through changes, or **Remove modification** to restore the point to its effective underlying state.

## Disable or enable a spawn point

Click **Disable** at the bottom of the **Object** tab to take the spawn point out of rescue, teleport, and the default start. Use **Enable**, **Undo**, or **Remove modification** to bring it back.

## Write the modification by hand

Click **Copy ID**, then add an entry to `modifications` in `Data/scene-patches.json`.

```json
"move-alarka-spawn": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/POIs/Alarka",
    "component": "Character.SpawnPoint",
    "structure": "spawn-point-v1"
  },
  "placement": {
    "mode": "fixed",
    "position": [0.0, 0.0, 0.0],
    "rotation": [0.0, 0.0, 0.0, 1.0]
  },
  "dependsOn": []
}
```

Use the scene name and coordinates from the inspected identity. Add `"active": false` to disable the spawn point. A spawn point target requires patcher 0.5.0 or later. Native **Save** raises the dependency minimum in `Info.json`.

## What the patcher checks

The patcher checks that the spawn point's scene is loaded and that its path identifies one spawn point. After applying the edit, the patcher checks placement and activity against the mod values. If either differs, it attempts to restore the previous state. If it can't verify restoration, the patcher reports incomplete cleanup. Click **Recheck** or reload the world before making further edits to the point.

## Limits

Automated tests use a controlled spawn point. The Railroader 0.6.3 runs did not establish rescue behavior, a default start without a start setup, a setup's use of a disabled point, or precedence when the map also declares native spawns. To move a point in a group, edit the point itself. A group that contains a spawn point cannot move as a whole.
