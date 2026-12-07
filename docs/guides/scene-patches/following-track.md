<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Follow a track or endpoint

Make a scene object move with a track or endpoint you select in the native map editor. You can use **Follow** on any group and any part, including road bridges and crossbucks, and on mileposts, Generic track markers, location signs, bridges, spawn points, station map icons, existing crossing masts and bells, a grade-crossing setup, a crossing without signals as a whole, and starter placement markers. Crossing pads don't support **Follow**; their track binding sets their place. This guide also explains how to keep a marker disabled when its activity follows a track group.

A following placement stores the object's position and orientation relative to the track. When the track moves, the object moves with it and keeps that relationship. A [snap](snapping-to-track.md) moves the object once and stores a fixed map position.

## Make an object follow a track

1. Open **Scene Patcher**, click **Refresh** in the command band, and select the object's row in the outliner, or select it in the world as described in [select world targets](select-world-targets.md).
2. Place the object where it belongs relative to the track first, with numeric placement, a snap, or a [transform gizmo](using-transform-gizmos.md).
3. On the **Placement** tab, click **Follow**. At the bottom of the tab, click **Track** and then a track segment, or click **Node** and then a track node. Check the candidate under **World choice** in the footer's first message slot. Click **Details** in the footer to read its identity, then click **Confirm**. The track the inspected object follows is marked green in the world and labeled `Follows: …`. That marking stays visible beside the blue candidate while you pick another track.
4. Click **Start** at the bottom of the tab. The object stays where it is. For a segment, the patcher takes the location on that segment nearest to the object, measured from end `a`. For an endpoint, it uses the node.

The **Placement** tab then shows the followed track under **Following** and the offset in the track's frame under **Offset**. The edit is one native Undo step. Save writes it to `Data/scene-patches.json` as a [following placement](scene-patch-file-v1.md#placement), `"mode": "following"` with a follow anchor of type `track`, and raises the patcher dependency to 0.5.0.

While the object follows the track:

- Moving or turning the followed segment or node in the native map editor carries the object with it a moment later. This changes neither the scene patch file nor the Undo history, and Undo of the track edit carries the object back.
- A placement edit, a snap, or a gizmo gesture moves the object and stores the new offset relative to the same track.
- When you move the group or the grade-crossing setup that holds a followed part, mast, or bell, that object stays on its track. The rest of the group or setup moves around it.
- **Stop** at the bottom of the tab stores the current placement as fixed placement. The object no longer moves with the track. While a new track or endpoint is confirmed, **Cancel** replaces **Stop** and clears that choice.
- **Remove modification** in the footer returns the object to its state without this mod's modification.

On every world load the patcher places the object relative to the track's current pose. If the followed segment or node no longer exists, or the distance lies outside the segment, the modification fails, the object stays where the game placed it, and the patcher reports the failure. It never substitutes another track.

A failed move restores the object's previous state. When that restoration cannot be verified, the object refuses further edits and stops following until **Recheck** succeeds or the world reloads.

A following placement changes only placement. It does not change a marker's binding, its named location, or its activity. Change a binding as described in [repair, replace, or detach a track-marker binding](repairing-track-bindings.md).

## Disable an object whose activity follows a track group

Some Generic marker objects, such as the Alarka speed sign, carry a `Track.TrackRelativePosition` that switches the object on and off with the track group of the marker's bound segment. The inventory shows `Track-relative targetActiveFollowsTrackGroup=True` for them. The **Track group** line under **State** on the **Object** tab then says that the object's activity follows its track group.

- Click **Disable** at the bottom of the **Object** tab to write `active: false`. The patcher keeps the object inactive, even if the game enables its track group later. The explicit disable also prevents a brief activation when the scene patch is applied again.
- Without an `active` mod value, the game keeps switching the object with its track group. A modification without `active` never releases a disable that another modification of the same object or another mod sets.
- **Enable** is unavailable because the track group controls the object's activity. The tooltip explains this. Use **Clear activity** to let the object follow its group again. A scene patch file that sets `"active": true` for it is refused.
- **Clear activity** removes `active` from the modification. The object follows its track group again. It becomes active if the group is enabled, or inactive if the group is disabled.
- **Remove modification** also removes the explicit disable and restores the object's binding, group subscription, and group-driven activity to what they would be without this mod's modification.

Rebinding such a marker moves its group subscription with it. The object then follows the new segment's group and no longer reacts to the old one. A detached marker follows no group. An explicit disable stays in place through a rebinding and through a gizmo drag, including its preview. Undo and Redo restore the binding, the subscription, and whether an explicit disable was in effect.

A scene patch file with an `active` value on a track-marker object needs patcher 0.5.0 because older versions can't keep a group follower inactive.

## Limits

In the native map editor only the edited mod's scene patch file applies, and scene patch editing moves its following objects while their track moves. In ordinary play, every applicable scene patch file places its following objects from the track's current pose at world load. The automated tests cover reconciliation of following placements, repeated application, refusal, restoration, explicit-disable precedence, native group activity, and their Undo, Redo, Save, and reload with controlled track and group fixtures. A Railroader journey is required for the native track and group behavior on a given build; the tested builds and fixtures are recorded with that journey. Group followers whose relative position activates another object, and objects whose group activation another component replaced, are refused. Multiplayer is not covered.
