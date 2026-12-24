<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Repair the construction segments of a rail bridge

If you split or replace the track on a rail bridge, set the bridge's construction segments to the new track. The construction controller (`Game.Mow.TrackConstructionScenery`) uses the segment IDs to find the track and its construction state to show or hide bridge parts. You need Scene Patcher 0.5.0 or later.

On the base-game map, you can set construction segments for these rail bridge constructions:

- `Bridge 1` at Bryson, with the controller on its top scene object.
- The `Almond Bridge`, with the controller on its top scene object.
- `Ela Bridge Scenery`, a separate controller that shows or hides the steel and abutments of `Ela Bridge`.

A plate girder bridge has no construction controller and no construction segments.

## Why a repair is needed

When you split a segment, the game replaces it with two segments with new IDs. Replacing a segment also removes its ID. The construction controller still looks for the old ID.

Deleting a construction segment of `Bridge 1` at Bryson left the bridge parts visible and caused an error at world load. Splitting a segment caused the game to report `Error during DidRestore of Bridge 1 (Game.Mow.TrackConstructionScenery)` at each load until the repair.

The game normally updates construction before Scene Patcher applies scene patch files. If one of the game's construction segments is missing and any scene patch file supplies a complete set on the loaded track, Scene Patcher delays the update to the frame after it applies the files. That check only decides whether the update waits. The bridge gets the last set in load order, even if a segment in that set is missing.

If a segment in the scene patch file is missing when the world loads, the bridge still gets its placement, its other settings, and the segment IDs from the file. **Problems** lists the missing segment. Set other segments to repair the bridge where it stands.

In Railroader 0.6.3, repairing `Bridge 1` removed the `DidRestore` error in a new game, a loaded save, and the Map Editor. A repair blocked by `dependsOn` left the game error after Scene Patcher reported the failed load. When a replacement segment was missing, the game reported its own error before Scene Patcher applied the scene patch file.

Under **Observed bindings** on the **Connections** tab, check the ID of each construction segment and look for missing segments. A missing segment or a segment without an ID appears under **Detected problems** on the **Object** tab. The outliner marks the construction with **!**. Click **Repair construction segments** below the problem to open the **Connections** tab. After the repair, the problem disappears.

If you inspect a part of `Bridge 1` or the `Almond Bridge`, its **Connections** tab also shows missing segments. Select the top scene object to repair them.

## Set the construction segments in the native map editor

1. Split or replace the bridge's track in the native map editor.
1. Open **Scene Patcher** and click **Refresh** in the command band. Under **Bridge** > **Rail bridges** in the outliner, select `Bridge 1`, `Almond Bridge`, or `Ela Bridge Scenery`.
1. On the **Connections** tab, click **Segment** under **Replacement targets**, click the new track in the world, and click **Confirm** in the footer.
1. Click **Picked** at the bottom of the tab. Scene Patcher adds the picked segment's ID to **Segments**, removes IDs of missing segments, and keeps IDs of existing segments.
1. Repeat the previous two steps for every segment the bridge stands on, such as both halves of a split segment. You can also type the IDs in the **Segments** field, separated by commas.
1. Click **Set**.
1. Click **Save** in the native map editor.

**Set** updates the construction segments without moving the bridge. You can enter the IDs in any order. The button is unavailable if the field is empty or already lists the construction's current segments.

When you click **Set**, Scene Patcher checks every ID before changing anything. If an ID matches zero or multiple segments in the loaded track, the edit leaves the construction as it was and names that ID. You can still restore the set from the map, even if one of its segments is missing.

After checking the segments, Scene Patcher writes the IDs to the controller. If the controller is enabled and the segments exist, it updates the visibility of the bridge parts. In Railroader 0.6.3, changing a replacement segment of `Bridge 1` at Bryson from **Complete** to **Not Started** hid the affected parts. Changing it back to **Complete** showed them again.

## Detach and clear

A construction controller needs track segments, so **Detach** is unavailable. The patcher refuses a hand-written `{ "detach": true }` at world load, with **Use file version**, or with **Import**. The construction keeps its segments. After **Use file version**, the footer names the refused modification and explains why. The **Changes** tab gives the reason under `Refused.` If you remove the modification there, native **Undo** puts it back in the scene patch file without applying it.

Click **Clear segments** to restore the construction segments without this mod. **Remove modification** on the **Changes** tab also removes the object's placement and activity settings from this mod. Use native **Undo** to reverse the edit and **Redo** to reapply it.

If **Clear segments**, **Remove modification**, or **Undo** restores a missing segment ID, Scene Patcher restores the IDs without updating visibility. The bridge parts keep the visibility set by the repair. If the controller updates later, it uses only the segments that exist. When all segments exist again in the Map Editor, Scene Patcher updates the bridge parts without **Set** or a reload.

## Ela Bridge Scenery

Use the **Placement** tab to move or rotate `Ela Bridge Scenery` or make it follow a track. The controller's helper marker moves. The bridge stays in place, with the same construction segments controlling the visibility of its parts. If you rebuild the track, set the new construction segments on the **Connections** tab.

To hide the bridge, disable `Ela Bridge` or its parts. The controller needs to keep running to show and hide bridge parts as construction changes, so **Enable** and **Disable** are unavailable for it. **Duplicate** is also unavailable.

## Write the relationship by hand

Copy the identity with **Copy ID** in the command band and add `relationships.constructionSegments` to the construction's modification:

```json
"repair-bryson-bridge": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Large Scenery/Bryson/Bridge 1",
    "component": "UnityEngine.Transform",
    "structure": "scene-object-v1"
  },
  "relationships": {
    "constructionSegments": {
      "segments": ["<first segment ID>", "<second segment ID>"]
    }
  },
  "dependsOn": []
}
```

For `Ela Bridge Scenery`, use `Game.Mow.TrackConstructionScenery` as the `component` and `bridge-construction-scenery-v1` as the `structure`. See [the scene patch file reference](scene-patch-file-v1.md#construction-segments) for every rule.

## If the edit fails

If an edit fails after writing the segments, Scene Patcher restores the previous IDs. If it can't verify the result, the footer reports incomplete cleanup and lists the segments left on the controller. To edit it again, click **Recheck** and wait for it to succeed, or reload the native map editor.
