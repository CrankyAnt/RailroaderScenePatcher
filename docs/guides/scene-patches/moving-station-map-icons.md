<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable a station map icon

Move a station map icon to show the station's new location in the map window. You can also disable or restore the icon. To move the station itself, including its track span, depot house, and station agent, use the native map editor.

The outliner lists each icon directly under `World/Map Labels/Station Icons` in the **Station map icon** category. Each has a `UI.Map.MapIcon` component, physical placement, and an **Enabled** setting. The outliner excludes the parent object and icons the game creates at runtime, such as cars and players. A station map icon target requires patcher 0.5.0 or later. Native **Save** sets the [dependency minimum](scene-patch-file-v1.md#dependency-minimum) from the scene patch file.

## Move a station and its icon

Move the native map data first. Then move the scene objects to the same place.

1. In the native map editor, move the station's track span, its depot house, and its station agent. The depot houses, such as `br-depot`, `an-newport-depot`, and `db-depot-asset`, are native Props.
2. Save in the native map editor.
3. In **Scene Patcher**, move the station map icon to the station's new place, as described in the next section.
4. Save again.

If the station has a group of scene objects for its buildings, see [groups and parts](moving-scene-objects.md).

## Move the icon in the native map editor

1. Open **Scene Patcher**, click **Refresh**, and search for the station. Select its row under **Station map icon**. You can also click **Select in world** and [select the icon in the world](select-world-targets.md). On the **Object** tab, confirm that **Identity** shows `station-map-icon-v1`. If an edit is unavailable, check the reason under **Supported edits**.
2. Click **Focus**. While you inspect the icon, its image appears at its position in the world, even if it's disabled.
3. On the **Placement** tab, click **Numeric**. Enter the position in map coordinates and, if needed, the rotation in degrees. Click **Apply**. You can also drag the icon with a [transform gizmo](using-transform-gizmos.md).
4. Open the map window and check the icon at the station's new location.

The icon moves immediately in the world. You can save, undo, or redo the change as described in [edit placement in the native map editor](editing-placement-in-the-map-editor.md). **Remove modification** restores the icon's effective underlying position.

In Railroader 0.6.3, a moved Bryson station icon appeared at its new map position in play. The test did not establish when an already open map refreshes.

## Disable or enable the icon

Click **Disable** at the bottom of the **Object** tab to remove the icon from the map's icon list.

Progression switches 13 station map icons on or off with their station at load and when industries change. An explicit disable keeps the icon off even when progression would switch it on. The **Object** tab and footer show an amber warning. Use **Enable**, **Clear activity**, **Undo**, or **Remove modification** to hand control back to the game.

If the game keeps an icon off and you haven't disabled it, **Enabled** reads `Yes, but currently switched off by the game`. If the patcher can't keep the icon off through progression on this load, **Disable** is unavailable and its tooltip gives the reason. See [objects the game switches](scene-patch-file-v1.md#objects-the-game-switches).

## Write the modification by hand

Click **Copy ID**, then add an entry to `modifications` in `Data/scene-patches.json`. See [scene patch file v1](scene-patch-file-v1.md).

```json
"move-bryson-icon": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Map Labels/Station Icons/<icon name>",
    "component": "UI.Map.MapIcon",
    "structure": "station-map-icon-v1"
  },
  "placement": {
    "mode": "fixed",
    "position": [0.0, 0.0, 0.0],
    "rotation": [0.0, 0.0, 0.0, 1.0]
  },
  "dependsOn": []
}
```

Use the scene name, path, and coordinates from the inspected identity. Add `"active": false` to disable the icon.

## What the patcher checks

The patcher checks that the icon's scene is loaded, the icon stands directly in `World/Map Labels/Station Icons`, and its map coordinates are readable. The icon's own hierarchy must have no missing script, rigidbody, or culler. A culler on one icon makes only that icon **Not editable**.

After the edit, the patcher verifies the icon's placement, activity, and parent. It also checks the map registration while both the icon and its parents are active. On failure it tries to restore the previous placement and activity. If it can't verify restoration, the patcher reports incomplete cleanup. Click **Recheck** or reload the world before making further edits to the icon.

## Limits

Automated tests check moves, activity, and restoration with controlled icons. In Railroader 0.6.3, the Bryson icon moved 300 m east and was absent at its old spot. The explicitly disabled Cochran icon stayed off the map after the Alarka Branch progression milestone and after Save & Quit and reload. Restoration of the moved icon in play and updates while the map is open remain unverified.
