<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Edit scene objects in Railroader

Use Scene Patcher to edit existing scene objects and save the changes with your mod. Railroader Scene Patcher is under development and has no official release or mod package.

## Choose where to edit

- Use the native map editor for track, industry spans, native spawns, and, in Railroader 0.6.3, station click spots. Make any native changes your scene edit needs first.
- For supported scene objects, open your mod's map definition in the native map editor and click **Scene Patcher**. The patcher saves changes to the edited mod, even for objects from inherited map layers. To apply your mod's native map changes to a save on the base-game map, use a map-changing script or a map patch.
- To edit the file in a text editor, see [Write a scene patch file](writing-scene-patch-files.md). For fields and version requirements, see the [v1 reference](scene-patch-file-v1.md).

A scene patch file applies to its scene target map and maps that inherit it. For a new file, the editor uses the bottom map layer. For an existing file, it keeps the scene target map already in the file. Tests cover the base-game map (`rr/bushnell-whittier`, terrain `rr/nc-bryson`) and maps that inherit it. Maps with a different terrain tile set still need testing.

## Find the object and check what it uses

1. Open **Scene Patcher** and click **Refresh**. Search the [outliner](inspect-scene-objects.md) by name, path, category, place, or marker ID. You can also [select an object in the world](select-world-targets.md) and click **Confirm** to inspect it.
2. On the **Object** tab, check **Identity**, **Supported edits**, **Detected problems**, and **Dependencies**. If you're writing JSON, click **Copy ID** for the scene target map and the object's stored identity. A path or display name alone can be ambiguous.
3. Check where the object stands on the **Placement** tab. Check what it uses on the **Connections** tab, even if the **Problems** filter is empty. A valid binding can point to the wrong track. After a native edit, Undo, or Redo, click **Refresh** and inspect the object again.

## Choose an operation

Use the **Placement** tab to change where an object stands. Available options depend on the object. You can use [numeric placement](editing-placement-in-the-map-editor.md#set-a-numeric-placement), the [gizmo](using-transform-gizmos.md), a [one-time snap](snapping-to-track.md), or [following placement](following-track.md). Use following placement when you want the object to move with the track.

A logical binding identifies what the game uses. [Rebinding a crossing pad](rebinding-crossing-pads.md) rebuilds the pad along the new track. [Replacing construction segments](repairing-construction-segments.md) makes the game show or hide bridge parts based on the new segments.

| What you want to change | Where to start |
| --- | --- |
| Fix a marker registration or a duplicate marker ID | [Track bindings](repairing-track-bindings.md), [replacement marker IDs](repairing-duplicate-marker-ids.md), and [mileposts](repositioning-mileposts.md) |
| Place starting cars or set whether they start derailed | [Starter placement](placing-starter-markers.md) and [guided tasks](completing-guided-tasks.md) |
| Move a location sign, a bridge, or a group with its colliders, culling, or terrain mask | [Location signs](moving-location-signs.md), [the Ela bridge](placing-bridges.md), and [Groups and parts](moving-scene-objects.md) |
| Move a station's map icon or a player spawn point | [Station map icons](moving-station-map-icons.md) and [spawn points](moving-spawn-points.md) |
| Place an existing depot model or station map icon at a new station | [Duplicate a scene object](duplicating-scene-objects.md) |
| Move an existing mast, bell, or crossbuck | [Existing crossing equipment](moving-crossing-equipment.md) and [crossbucks](moving-scene-objects.md#crossbucks-at-unprotected-crossings) |
| Remove obsolete detection or cover another track at an existing crossing | [Correct coverage](correcting-crossing-coverage.md) or [add detection](adding-crossing-detection.md). Check the approach spans and island for every affected circuit before applying. |
| Add a mast to an existing crossing | Duplicate a crossing mast and place the mod object near the crossing controller. It joins the nearest controller within 100 meters. See [duplicate a crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast). |
| Choose a crossing bell sound | Select the crossing controller and choose a sound on its **Connections** tab. See [correct crossing coverage](correcting-crossing-coverage.md#choose-the-crossing-bell-sound). |

## Save, restore or recover

Use native **Undo** and **Redo** to step through completed edits. Click **Remove modification** to restore an existing target to its effective underlying state, or click **Delete** to remove a mod object and its owned relationships. Save to keep the removal. See [save, retry, and reload](editing-placement-in-the-map-editor.md#save) for partial writes, the dependency in `Info.json`, and what happens to Undo and Redo history on reload.

If an edit fails, read the reason in the footer and click **Guide** for help with that action. If cleanup is incomplete, use **Recheck** as described in [retry after a failed edit](editing-placement-in-the-map-editor.md#retry-after-a-failed-edit). For a protected file, open **Session details** and follow [recover a protected scene patch file](recover-scene-patch-files.md).

For multiplayer testing, install the supplying mod and a compatible patcher on the host and each client. Allow DLL mods on each computer. Each peer applies the scene patch file to its own world. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer) for loading, reconnecting, and what the tests cover.
