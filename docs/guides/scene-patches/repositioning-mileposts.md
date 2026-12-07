<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Reposition or rebind a milepost

Move, rotate, or disable a milepost, or set, replace, or detach its track binding. The post displays a mile value beside the track. `Helpers.MilePost` stores its prefix, origin flag, and mile value. `Track.TrackMarker` stores its track binding. `Helpers.TextSynchronizer` holds the displayed text.

Moving a post leaves its track binding in place. Changing the binding leaves the post where it stands. The binding stores a segment ID, a segment end, and a distance in meters from that end. The track graph registers the marker under that segment.

The post keeps its model, mile value, prefix, origin flag, and displayed text. The game caches the origin post the first time it looks up the prefix. Editing the location keeps that cache entry. Milepost modifications require patcher 0.5.0 or later. Native **Save** writes the dependency.

## What qualifies

Use the **Object** tab to check that the post is in the **Milepost** family and **Identity** shows `milepost-v1`. If an edit is unavailable, check the reason under **Supported edits**. To qualify, the post must meet these conditions.

- It has one `Helpers.MilePost`, one Generic `Track.TrackMarker` with a non-empty marker ID, and a `Helpers.TextSynchronizer`.
- Its scripts are present and it has no `Track.TrackCurveMeshBuilder`.
- Only the milepost itself listens to the marker's location changes.
- If the post's `Track.TrackRelativePosition` follows a track group, it must switch the post itself on and off using its own activation callback.
- Only the milepost and that `Track.TrackRelativePosition` can hold a direct reference to the marker. No new-game car placement can use it. If the patcher can't read every field that could reference a marker, all marker edits stay unavailable until the next check.
- An enabled, active marker whose track location resolves must have one matching named location. A marker with a broken or detached binding has no named location. An inactive or disabled marker also has none.

## Move, rotate, or disable the milepost in the native map editor

1. Open **Scene Patcher** and select the post under **Mileposts**. You can also use **Select in world**. See [select world targets](select-world-targets.md).
2. On the **Placement** tab, use **Numeric**, **Gizmo**, or **Snap** to set the placement. See [edit placement in the map editor](editing-placement-in-the-map-editor.md) and [use transform gizmos](using-transform-gizmos.md). Click **Follow** if the post should [follow a track or endpoint](following-track.md). The binding stays in place. The patcher checks the mile value and displayed text after each edit.
3. To hide the post, click **Disable** at the bottom of the **Object** tab. If a track group controls its activity, it stays off when the group turns on. For these posts, **Enable** is unavailable and its tooltip gives the reason. Click **Clear activity** to return control to the [track group](following-track.md#disable-an-object-whose-activity-follows-a-track-group).

## Set, replace, or detach the binding in the native map editor

1. On the **Connections** tab, check **Current binding** for the stored segment, end, and distance. Each track location registered under the marker ID appears as a **Named location**. The row tells you if another object holds that location.
2. In **Track location (m)**, enter the segment ID, **End** (`a` or `b`), and **Distance** in meters. To fill the **Segment** field from the world, click **Segment** under **Replacement targets**, click the track, and click **Confirm**.
3. Click **Set** to save the binding to the modification. Click **Detach** to remove the binding or **Clear binding** to restore its effective underlying value.

The patcher refuses the edit if the segment is missing or ambiguous, or the distance exceeds its length. Use native **Undo** and **Redo** to reverse or repeat each edit. Click **Remove modification** to restore the post's effective underlying placement, activity, and binding.

## Write the modification by hand

Click **Copy ID**, then add an entry to `modifications` in `Data/scene-patches.json`. See the [milepost reference](scene-patch-file-v1.md#milepost).

```json
"move-milepost-t46": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Mile Posts/T-46",
    "component": "Helpers.MilePost",
    "structure": "milepost-v1"
  },
  "placement": { "mode": "fixed", "position": [1025.0, 1.0, 2.0], "rotation": [0, 0, 0, 1] },
  "relationships": {
    "trackMarker": { "segment": "Stky0cg9c", "end": "b", "distance": 266.9192 }
  },
  "dependsOn": []
}
```

Omit `placement` or `relationships.trackMarker` to keep that setting from the loaded scene. Set `trackMarker` to `{ "detach": true }` to detach the binding. The patcher applies the placement and binding on every world load. Repeated application leaves the post at the same position with one registration.

## Limits

Automated tests use a controlled track graph. They check placement, binding, detach, explicit disable of a group-driven post, and refusal of missing and ambiguous mileposts and replacement tracks. They also check a scene target map that is not the loaded map, order-independent dependencies, repetition, the origin cache entry, preflight refusal, failure after a change with restoration or guarded retry, Undo, Redo, clear, removal, Save, and reload.

When the target and track are ready, the patcher can repair a milepost binding before the game checks it. Some edits, such as a binding change combined with following placement, have to wait for normal world-load application. In that case, the game's "not on the track" warning can appear before the repair. See [repair feedback](repairing-track-bindings.md#repair-feedback-in-the-native-map-editor).

In Railroader 0.6.2, a trial changed T-46's binding from `Stvw` to T-47's location on `Stky0cg9c`, changed it again, and restored it. With the T prefix cache populated, the cache still held T-46 and T-47 still used it as its origin. The displayed `47` and both mile values stayed the same. A cache entry from before the trial, other prefixes, changes to track groups, reload, and persistence still need testing.
