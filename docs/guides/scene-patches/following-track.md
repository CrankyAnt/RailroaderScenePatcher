<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Follow a track or endpoint

Use **Follow** in the native map editor to keep a scene object in place relative to a track segment or endpoint as the track moves. **Follow** is available for groups and parts, including road bridges and crossbucks. It also works for mileposts, Generic track markers, location signs, bridges, spawn points, station map icons, existing crossing masts and bells, grade-crossing setups, entire crossings without signals, and starter placement markers. A crossing pad already takes its position from its track binding.

A following placement stores the object's position and rotation relative to the track. Use a [snap](snapping-to-track.md) if you only need to move the object onto the track once.

## Make an object follow a track

1. Open **Scene Patcher** and click **Refresh** in the command band. Select the object's outliner row or [select it in the world](select-world-targets.md).
2. Place the object where you want it with numeric placement, a snap, or a [transform gizmo](using-transform-gizmos.md).
3. On the **Placement** tab, click **Follow**. Click **Track** and select a segment, or click **Node** and select a node. Check the candidate under **World choice**. To see the candidate's identity, click **Details**. Then click **Confirm**. If the object already follows a track, its green `Follows: …` marking stays visible beside the blue candidate while you choose a new track.
4. Click **Start**. The object stays where it is. Scene Patcher uses the nearest point on the segment, measured from end `a`, or the selected node.

On the **Placement** tab, **Following** shows the follow anchor and **Offset** shows the object's offset from it. The edit adds one native Undo step. Save writes a [following placement](scene-patch-file-v1.md#placement) to `Data/scene-patches.json` with `"mode": "following"` and a follow anchor of type `track`. It sets the patcher dependency to at least 0.5.0.

While the object follows the track:

- Moving or turning a followed segment or node carries the object with it a moment later, without changing the scene patch file or adding a separate history step. Undo the track edit to move the object back.
- Use numeric placement, a snap, or a gizmo to change the object's offset while keeping the follow anchor.
- Move a group or grade-crossing setup and any following part, mast, or bell keeps its placement relative to the track.
- To keep the object at its current map position, click **Stop**. If you have confirmed a new segment or node, click **Cancel** to clear that choice and show **Stop** again.
- To return the object to the state it has without this mod's edit, click **Remove modification**.

When the world loads, Scene Patcher places the object relative to the track's current position and rotation. If the segment or node is missing or the distance lies outside the segment, the object stands at the last place stored in the scene patch file, and **Problems** lists it. Scene Patcher stores that place when you click **Start**, change the offset, or save, so it's where the object stood at the last Save, also if only the track moved. For a following placement without a stored place, Scene Patcher reports the failure and leaves the object where the map placed it.

If a move fails, Scene Patcher attempts to restore the object's previous state. If it can't verify the restoration, edits and following stop until **Recheck** succeeds or you reload.

A following placement keeps the marker's binding, named location, and activity. To edit the binding, see [repair, replace, or detach a track-marker binding](repairing-track-bindings.md).

## Disable an object whose activity follows a track group

Some Generic track markers, such as the Alarka speed sign, turn on and off as the track group of their bound segment turns on and off. Check the **Track group** line under **State** on the **Object** tab.

- To keep the object inactive when its track group turns on, click **Disable** on the **Object** tab. Scene Patcher writes `active: false`. Applying the scene patch again won't briefly activate the marker.
- With no `active` mod value, the game switches the object with its track group. An entry without `active` also leaves any explicit disable from another modification in effect.
- The object's track group controls its activity, so **Enable** is unavailable. Scene Patcher also refuses a scene patch file entry that sets `"active": true` for the object.
- To return control to the track group, click **Clear activity**. This removes `active` from the modification. The object follows the group's current enabled or disabled state.
- **Remove modification** clears the explicit disable and restores the binding and track group behavior the object would have without this mod's modification.

Rebinding a marker switches it to the new segment's track group. Detaching the marker leaves it with no track group to follow. An explicit disable stays in effect while you rebind the marker or drag it with the gizmo, including during the preview. Undo and Redo restore the binding, track group subscription, and any explicit disable.

A scene patch file with an `active` value on a track-marker object needs patcher 0.5.0 because older versions can't keep a group follower inactive.

## Limits

In the native map editor, Scene Patcher applies the edited mod's scene patch file and the files of the mods that own your map's layers. It moves their following objects as you edit the track. In play, Scene Patcher applies all matching scene patch files and places their following objects when the world loads. Scene Patcher refuses activity edits if the track group activation switches a different object or another component has taken over that activation.
