<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move player spawn points

Move, rotate, disable, or restore a scene spawn point to choose where players start, teleport, and arrive after rescue on your map. For the general native map editor workflow, including Save, Undo, and Redo, see [edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md). For the JSON fields, see [scene patch file v1](scene-patch-file-v1.md#spawn-point).

## Scene spawn points and native spawns

A scene spawn point is a scene object with a `Character.SpawnPoint` component. The base-game map has 22 scene spawn points under `World/POIs`, with names such as `Alarka` or `Bryson` for their locations. The outliner lists each one once under the **Spawn point** category.

A native spawn is an entry in the `spawns` section of a map's `Map.json`. Edit native spawns in the native map editor's **Spawns** category. The patcher doesn't list or change them. The base-game map declares no native spawns.

## What the game uses a spawn point for

On the **Object** tab, **Use in the game** lists how the game uses the inspected spawn point. It lists a new game start only if the game is expected to start there. Use the following descriptions to decide what to check in a test save.

- **New game:** when the map declares no native spawns, a new game without a start setup is expected to start at the active spawn point with the highest priority. The tab shows this use only on that spawn point. If several active spawn points share that priority, the game doesn't specify which it chooses: each of them says that a new game starts at one of them, and none is named as the start. If the priority of another active spawn point can't be read, the tab says that the game might start there instead. If the map has native spawns, the new game is expected to use those instead, and no spawn point shows this use. A disabled spawn point never shows it.
- **Rescue:** a stuck player is expected to be moved to the closest active spawn point.
- **Teleport:** the `/tp` console command is expected to offer each active spawn point by its object name and jump to where it stands.
- **Start setup:** when the game applies an active start setup to a company with no cars and no balance yet, the new company game is expected to start at the spawn point that setup names, even if the point is disabled. The tab names each such setup by its identifier, or by its object name if it has no identifier. It hasn't been established whether a start setup or the map's native spawns take precedence when both exist, so if the map has native spawns, the tab names the setup without saying that the game starts at the spawn point.

The game reads a spawn point's position and rotation each time it uses it. In Railroader 0.6.3, `/tp alarka` took the player to the moved Alarka point. A new East Whittier company game without native spawns used the moved spawn point named by its start setup. Removing the modification returned the new company's start to the position set by the loaded map.

A new game reads its start spawn point while the map loads. The patcher applies spawn point modifications just before that read, ahead of the rest of the scene patch file. A spawn point modification that depends on another modification or uses a following placement must wait for normal world-load application. In that case, the new game starts at the spawn point's position on the loaded map.

## Move a spawn point

1. Open **Scene Patcher**, click **Refresh** in the command band, open the **Spawn point** category, and select the spawn point's row in the outliner. The **Identity** section of the **Object** tab shows the structure `spawn-point-v1`. If **Supported edits** lists the spawn point's edits under **Unavailable:**, the reason on that line follows.
2. Click **Focus** in the command band. A spawn point has no model, so it shows a [helper marker](select-world-targets.md#helper-markers-for-invisible-objects): a square marker with a `+` on its pivot, inside the spawn point icon, a standing figure.
3. On the **Placement** tab, enter the position in map coordinates and the rotation in degrees in **Numeric** mode and click **Apply**, or drag the [transform gizmo](using-transform-gizmos.md).

The spawn point moves at once, and its helper marker moves with it. Save, Undo, Redo, and **Remove modification** in the footer work as for other objects. Removal returns the spawn point to the placement the loaded map gives it.

## Disable or enable a spawn point

Click **Disable** at the bottom of the **Object** tab to take the spawn point out of rescue, teleport, and the default start. Click **Enable**, Undo, or **Remove modification** to bring it back.

## Write the modification by hand

Copy the identity with **Copy ID** in the command band and add a modification to the `modifications` object of `Data/scene-patches.json`:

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

Use the scene name and coordinates from the inspected identity. Add `"active": false` to disable the spawn point. A spawn point target requires patcher 0.5.0 or later; the native map editor's Save raises the dependency minimum in `Info.json`.

## What the patcher checks

Before changing a spawn point, the patcher checks that its scene is loaded and its path identifies exactly one spawn point. After the change, it checks the placement and activity against the mod values. If either differs, the modification fails and the patcher restores the previous placement and activity. If it can't verify restoration, it reports incomplete cleanup. Further edits to the spawn point stay blocked until **Recheck** succeeds or the world reloads.

## Limits

Automated tests check placement and activity with a controlled spawn point. The Railroader 0.6.3 runs did not establish rescue, the default start without a start setup, the behavior of an inactive point named by a start setup, or precedence when a map also supplies native spawns. A group that contains a spawn point cannot be moved as a whole. Edit each spawn point in its own family.
