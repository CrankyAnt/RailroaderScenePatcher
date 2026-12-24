<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Rebind a crossing pad and regenerate its geometry

A crossing pad is the road surface over the rails at a grade crossing. Its track binding sets the pad's position along the curves. To move a pad, change the track binding or use the gizmo on the **Connections** tab. The **Placement** tab offers no edits for it.

The game builds the pad mesh when the pad first comes close to the camera or into view. Changing the stored location alone leaves that mesh in place. Scene Patcher rebuilds the mesh and updates culling after a binding change. When you save a crossing pad modification in the Map Editor, Scene Patcher records the dependency on version 0.5.0 or later.

## What qualifies

The patcher can rebind a pad only when it meets all these requirements:

- The object has exactly one `Track.TrackMarker`, of type `Crossing` or `Generic`, with a non-empty marker ID, and exactly one `Track.TrackCurveMeshBuilder` with a mesh container and a mesh profile.
- The object has no `Helpers.MilePost` and no missing script.
- No other component listens to the marker's location changes.
- If the object has a `Track.TrackRelativePosition`, it doesn't switch the pad on or off with a track group.
- Only the `Track.TrackRelativePosition` and pad builder on the pad object can reference the marker. No new-game car placement uses it. If Scene Patcher can't check every possible reference, it refuses marker edits until the next check.
- While the pad is enabled and active, the marker has one named location matching its stored track location. Otherwise, it has no named location.

These requirements also cover pads at crossings with signals. The controller reads its own circuits and detection spans independently of the pad marker.

The inventory shows a supported pad as a `Crossing pad marker` with the structure `crossing-pad-v1`. If you can't set its track binding, check **Supported edits** on the **Object** tab for the reason. The **Problems** filter includes an enabled pad with a broken binding.

## Set or replace the binding in the native map editor

1. Open **Scene Patcher**. Select the pad under **Grade crossing** in the outliner or use [**Select in world**](select-world-targets.md).
2. On the **Connections** tab, find **Crossing pad binding**. **Track binding** shows the stored segment, end, and distance. Under **Observed bindings**, check **Registered track location** and **Registration owner** for each registration under this marker ID.
3. In **Track location (m)**, enter the segment ID in **Segment**, enter `a` or `b` in **End**, and enter the distance along the segment from that end in **Distance**. When you enter or select a segment for an empty binding, **End** defaults to `a`.

   The game builds the pad from end A. If you enter `b`, Scene Patcher subtracts your distance from the segment length to store the same point measured from end A. The note below the row shows the converted distance, for example `The patcher stores the same location as 100.945 m from End A.`

   Enter a distance from zero up to the **Segment length** beside the row. While you work in these fields, the patcher marks the segment in the world and labels **End A** and **End B**.

   To select the segment in the world, click **Segment** in **Replacement targets**, click the track, then click **Confirm** in the footer. The confirmed segment fills the **Segment** field.
4. Click **Set** at the bottom of the tab.

## Move the pad along its track with the gizmo

Open the pad's **Connections** tab. When **Segment** names a loaded segment, the gizmo appears at the entered location or, if that location is invalid, at the segment's midpoint.

Drag the arrow along the track or drag the square in the ground plane. The gizmo follows the nearest point on that segment and stops at either end. The fields update as you drag and the ends are marked in the world. The gizmo measures distance from end A.

Scene Patcher previews the new pad as you drag. Release the mouse button to set the binding there, or press <kbd>Esc</kbd> before releasing to restore the pad and the fields. Releasing at the starting point leaves the binding as it was. To set the location in the fields directly, click **Set**.

Scene Patcher checks the segment, end, and distance before changing the pad. Use an existing segment, end `a` or `b`, and a distance on the segment. If the distance is outside the segment, the refusal gives the segment length. A refusal leaves the binding, registration, and mesh as they were.

If a short neighboring segment prevents the game from building the pad at the new location, Scene Patcher restores the previous state and tells you to move the pad along the track.

Scene Patcher updates the marker registration as for a Generic marker, then runs the game's pad builder. The builder places the mesh along the curves at the new location and moves the culling sphere to the mesh bounds. On the next frame, the game decides whether to show the mesh. The pad object stays in place.

The patcher checks the stored location and the marker's registration. It also checks that the new mesh matches the pad's location, position, and length and that the culling sphere follows it. If a check fails, Scene Patcher restores the previous location and verifies that the rebuilt mesh matches the mesh from before the edit.

## Change the pad length

1. Select the pad and open the **Connections** tab in the full window.
2. In **Pad length (m)**, enter the total length in meters.
3. Click **Set length**. The game rebuilds the pad along its bound track at the same marker location.
4. Click **Save** in the Map Editor to record the length in the scene patch file.

If the track is too short for the pad at that location, enter a shorter length.

To restore the pad's length without this mod's setting, click **Clear length**, then click **Save** again. Any track binding you've set in this mod still applies.

## Detaching is refused

To hide a pad, disable it. **Detach** is unavailable because the game needs a track location to generate the mesh and logs an error each time it tries without one. A modification that detaches a pad fails before changing anything.

## Activity

A disabled pad keeps its binding without a registration or a culling sphere. Enabling it registers it again.

## Track changes

When you edit a pad, Scene Patcher records the curves the game uses to build it. The game reads them from the marker location out to half the pad's length in both directions. Moving a track node can change those curves even when the binding stays the same.

Scene Patcher checks for track changes four times a second during editing. It waits for the changed curves to match across two checks before rebuilding the pad, so a drag that keeps changing the curves doesn't rebuild it on every check. Native **Undo** and **Redo** of the track edit also update the pad to the current track. While track stays the same, the check can compare its recorded summary without building curves.

When you remove the modification, Scene Patcher restores the loaded map's binding. It rebuilds the pad from the current track if the geometry needs to change.

## Undo, clear and remove

Use native **Undo** and **Redo** to restore or reapply the binding, its registration, and the matching mesh. A pad whose restored binding isn't on the track has no mesh until you repair the binding or the track is back. Click **Clear binding** at the bottom of the tab to restore the underlying binding and mesh while keeping this mod's other edits to the pad. Click **Remove modification** in the footer to restore its underlying binding, registration, activity, and pad length. Scene Patcher rebuilds the mesh if needed.

If an edit fails and Scene Patcher can't verify restoration, the footer reports incomplete cleanup. Click **Recheck** and wait for it to succeed, or reload the world before editing the pad again.

## Write the binding by hand

Click **Copy ID** in the command band to copy the inspected pad's identity. Add the modification under an ID you choose in `modifications` in `Data/scene-patches.json`. See [scene patch file v1](scene-patch-file-v1.md).

```json
"bind-crossing-pad": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Roads Wilmot/Crossing Unprotected/Crossing Pad",
    "component": "Track.TrackMarker",
    "structure": "crossing-pad-v1"
  },
  "relationships": {
    "trackMarker": { "segment": "Sj7c", "end": "a", "distance": 186.9477 }
  },
  "dependsOn": []
}
```

Set `"end": "a"` to measure from end A or `"end": "b"` to measure from end B. For end B, Scene Patcher registers the pad at the same point measured from end A. The game builds the pad there and Scene Patcher leaves the file as written.

Use `relationships.trackMarker` to move an existing pad. The patcher refuses `placement` for it.

At world load, Scene Patcher applies the binding and builds the pad once. Reapplying the same binding leaves the mesh in place and keeps one registration.

## Limits

Automated tests use a controlled track graph and pad builder. They cover rebinding, replacement, repair, repeated application, and refusals for missing or ambiguous segments, distances outside the track, and detach. They also cover dependency isolation, map mismatch, failed generation and mesh restoration, incomplete cleanup and guarded retry, Undo, Redo, clear, removal, Save, and reload. Gizmo tests cover the starting point, measurement from end A, and the limit at each end. These tests run outside Railroader.

Research on Railroader 0.6.2 checked pad Mg74 at `World/Roads Wilmot/Crossing Unprotected/Crossing Pad`. After a one-meter binding change, the mesh and culling sphere stayed where they were for at least 17 seconds. Running the game's pad builder shifted the visible pad along the track. Restoring the binding and running the builder again restored the recorded vertex signature, bounds, and culling sphere.

An in-game test in Railroader 0.6.2 with patcher commit `a282015` used the same pad while editing a test mod. The inventory listed Mg74 as a `Crossing pad marker` with `crossing-pad-v1`, binding Sj7c end a at 185.9477 and one registration owned by the marker, and offered no detach. Setting the binding to 186.9477 shifted the visible pad about one meter along the track while the pad object kept its position, and a ten-meter check shifted it clearly. The graph then had one registration at the new location. A missing segment and a distance beyond the segment were refused without change. Native Undo returned the pad to its baseline alignment on the road and Redo restored the rebound pad. Remove modification returned the baseline and its Undo the rebound pad. After Save and a native map editor reload, the scene patch file contained one modification and the pad showed the saved binding with one registration. While the inspected pad stayed in view during camera movement, the inventory did not become stale because of the pad.

A second in-game test with patcher commit `ab2816f` measured the pad geometry with the camera beside it. Before the edit, the pad had one generated mesh object with 1300 vertices, and its culling sphere matched the mesh bounds. The rebinding to 186.9477 changed the vertex hash and moved the bounds and the culling sphere 0.993 meters along the track; the sphere stayed aligned with the new bounds and the radius stayed 4.307 meters. Native Undo, and Redo followed by Remove modification, each restored the original vertex hash, bounds, and culling sphere exactly. A pad far from the camera had no generated mesh yet, as the game generates it only when it comes near.

The in-game results cover this pad, game build, and test fixture. The tests left mesh counts after reload, other pads, and multiplayer unverified.

The mesh comparison covered generated vertex positions and counts, bounds, and mesh positions. It left triangle indices, materials, and other renderer properties unverified.
