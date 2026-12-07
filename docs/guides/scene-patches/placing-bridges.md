<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable a bridge with its collision

Move, rotate, disable, or restore the Ela bridge with its colliders and culling. Moving the bridge moves everything in its hierarchy. Nearby track, generated trestles, and construction scenery stay in place.

The Ela bridge belongs to the Bushnell-Whittier map layer. Its path is `World/Large Scenery/Ela/Ela Bridge`, and it has a `Helpers.Culling.RendererCuller` component. To edit Bryson Bridge 1, the Almond Bridge, a plate girder bridge, or a road bridge, use the instructions for [rail bridges outside Ela](moving-scene-objects.md#rail-bridges-outside-ela) or [road bridges](moving-scene-objects.md#road-bridges). Bridge targets require patcher 0.5.0 or later. Native **Save** sets the [dependency minimum](scene-patch-file-v1.md#dependency-minimum) from the scene patch file.

## Move the bridge in the native map editor

1. Open **Scene Patcher**, click **Refresh**, and select `Ela Bridge` in the outliner. You can also click **Select in world** and [select the bridge's marking](select-world-targets.md). On the **Object** tab, confirm that **Identity** shows `bridge-colliders-v1`. If an edit is unavailable, check the reason under **Supported edits**.
2. Click **Focus** to see the bridge and the track.
3. On the **Placement** tab, click **Numeric**. Enter the position in map coordinates and the rotation in degrees, then click **Apply**.

The bridge and its colliders move at once. You can save, undo, or redo the change as described in [edit placement in the native map editor](editing-placement-in-the-map-editor.md). **Remove modification** restores the bridge's effective underlying placement.

Check the alignment in the world and adjust the placement by hand if needed. During testing, the track and the sampled trestles stayed in place when the bridge moved. Train behavior on a moved or disabled bridge still needs testing.

## Disable or enable the bridge

Click **Disable** at the bottom of the **Object** tab to hide the bridge and stop its colliders from colliding. The patcher preserves each collider's enabled setting. Use **Enable**, **Undo**, or **Remove modification** to restore the same collision.

In the inspected build, the construction controller references the abutments and steel below the root. The patcher refuses a bridge whose root is itself a construction target. Whether an explicit disable keeps the bridge off through later construction changes still needs testing.

## Write the modification by hand

Click **Copy ID**, then add an entry to `modifications` in `Data/scene-patches.json`. See [scene patch file v1](scene-patch-file-v1.md).

```json
"place-ela-bridge": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Large Scenery/Ela/Ela Bridge",
    "component": "Helpers.Culling.RendererCuller",
    "structure": "bridge-colliders-v1"
  },
  "placement": {
    "mode": "fixed",
    "position": [0.0, 0.0, 0.0],
    "rotation": [0.0, 0.0, 0.0, 1.0]
  },
  "dependsOn": []
}
```

Use the scene name and coordinates from the inspected identity. Add `"active": false` to disable the bridge.

## What the patcher checks

The patcher requires active parents and an enabled renderer culler on the bridge root. The root itself can be disabled. The bridge hierarchy needs at least one collider and must have no rigidbody or track-owned component such as `Track.*` or `AutoTrestle`. The construction controller must leave the root alone. The bridge must still have the colliders, shapes, and positions relative to the root that the patcher saw when it first found the bridge on this load.

After the edit, the patcher checks the root's placement and activity against the mod values. It checks each collider's identity, shape, position relative to the root, and activity. It also checks the nearby generated trestles and the construction controller for unintended changes. On failure it tries to restore the bridge. If it can't verify restoration, the patcher reports incomplete cleanup. Click **Recheck** or reload the world before making further edits to the bridge.

## Limits

Automated tests use a controlled bridge. The patcher compares loaded trestles within 250 m of the bridge's first observed position and skips mesh collider bounds.

A native test in Railroader 0.6.2 build 26335745 with patcher source `afe9d1b` checked Ela bridge only. Its seven box colliders kept their shape and followed the root through a move, disable, native Undo and Redo, removal, Save, and a native map editor reload. There were still seven colliders after reload. A disposable test ball made contact with a collider at the original, moved, restored, and reloaded positions. The two sampled trestles and the sampled construction relationships stayed in place. Other bridges and builds, ordinary-play loading, origin shifts during edits, collision under trains, construction-state transitions, and multiplayer still need testing.
