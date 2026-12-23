<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Repair, replace, or detach a track-marker binding

Set, replace, or detach the track binding of a **Generic track marker**, such as a yard-limit or station sign. The binding is a segment ID, an end, and a distance in meters from that end. The track graph registers the location on that segment so the game can look it up by marker ID.

Edit placement or activity separately if you need to move the object or switch it on or off. You can set all three values in the same modification. A track binding modification needs Scene Patcher 0.5.0 or later. When you save, the patcher uses the file's contents to set the required version. See [the scene patch file reference](scene-patch-file-v1.md#dependency-minimum).

## What qualifies

A supported Generic track marker meets these requirements.

- The object has exactly one `Track.TrackMarker` of type `Generic` with a non-empty marker ID.
- It has no `Helpers.MilePost`, `Track.TrackCurveMeshBuilder`, or missing script.
- No other component listens for changes to the marker's location.
- If a `Track.TrackRelativePosition` switches the object with a track group, it must switch the object itself, with no replacement callback from another component.
- Only the `Track.TrackRelativePosition` on the same object can reference the marker. No new-game car placement uses it. If Scene Patcher can't check every possible reference, it refuses marker edits until the next check.
- While the marker is enabled and active, it has one named location that matches its stored track location. Otherwise it has no named location. A registration that belongs to another holder of the same ID doesn't count.

These conditions also apply to a Generic marker in a grade-crossing setup, such as a whistle sign below a `Track.Crossings.GradeCrossingController`. The controller reads its circuits and spans, and the auto engineer uses the pad's `Crossing` marker to sound the horn. The crossing pad and its `Crossing` markers have their own operations.

If an edit can't update something that uses the marker's location, the refusal names what uses it. If the object's activity follows its track group, rebinding also moves its group subscription to the new segment's group. See [follow a track or endpoint](following-track.md#disable-an-object-whose-activity-follows-a-track-group).

The inventory lists these objects in the **Generic track marker** family with the structure `track-marker-v1`. If a marker doesn't meet the requirements, check **Supported edits** on the **Object** tab for why **Set track binding** is unavailable. The inventory excludes non-Generic markers that no other family covers, including signals.

For other supported objects, see [starter placement markers](inspect-scene-objects.md#starter-placement-markers), [rebind a crossing pad](rebinding-crossing-pads.md), [reposition or rebind a milepost](repositioning-mileposts.md), or [correct crossing coverage](correcting-crossing-coverage.md).

## Set or replace the binding in the native map editor

1. Open **Scene Patcher**, click **Refresh** in the command band, and select the marker's row in the outliner. You can also use **Select in world**, as described in [select world targets](select-world-targets.md).
2. On the **Connections** tab, check the segment, end, and distance under **Track binding**. The bound track appears green while the tab is open. Under **Observed bindings**, check **Registered track location** and **Registration owner** for the game's registrations under this ID. For an enabled marker with a missing segment, see **Detected problems** on the **Object** tab. For a disabled marker or an empty binding, read the **Marker binding note**.
3. In **Track location (m)**, enter the segment ID in **Segment**, `a` or `b` in **End**, and the distance in meters in **Distance**. You can type either case for the end. Segment IDs are case-sensitive, so `S377` and `s377` differ. To pick a location in the world, click **Segment** under **Replacement targets**, click the track, and click **Confirm** in the footer. The fields fill with the segment, end, and distance at the point you clicked. After you edit **Segment**, click **Picked** to fill it again with the confirmed segment.
4. Click **Set** at the bottom of the tab.

Scene Patcher checks the segment, end, and distance before making a change. Use a segment that exists in the loaded track graph, an end of `a` or `b`, and a distance within that segment. A refusal leaves the marker's binding and registration in place.

A track edit that removes a segment, such as **Dissolve**, leaves the marker's named location under the old segment until reload. You can repair it immediately in Scene Patcher, which removes the old registration and adds the new one. If the game has a named location on a segment that still exists and that location differs from the marker's stored location, Scene Patcher reports that the track information is out of sync. Reload the Map Editor, then try the edit again.

After the check, Scene Patcher removes the previous registration and writes the new location. For an enabled and active marker, it registers the new named location. It also registers any map label below the marker again so the label dims with the new location's track group.

Scene Patcher verifies the stored location, the new registration for an active marker, and the track group of each registered map label. If a check fails, it restores the earlier stored location and registration.

## Detach the marker

Click **Detach** at the bottom of the tab. The marker loses its stored track location and the game can no longer look it up by marker ID. Its placement and activity stay as they were. The scene patch file records `"detach": true`. If you omit the relationship, the marker keeps its binding.

## Undo, clear and remove

Native Undo and Redo reverse and reapply each binding edit together with its registration. To remove only this mod's binding change, click **Clear binding** at the bottom of the **Connections** tab. The marker returns to the binding the loaded map gives it and keeps the mod's placement and activity settings.

To remove the whole modification, click **Remove modification** in the footer. This returns the binding, registration, placement, and activity to the loaded map's values. Other objects' modifications stay applied.

If an edit fails and Scene Patcher can't verify restoration, the footer reports incomplete cleanup. Click **Recheck** and wait for it to succeed, or reload the world before another edit. **Recheck** refuses if the named location differs from the stored location.

## Activity and registration

A disabled marker keeps its binding without a registration. When it is enabled, the game registers it at the bound location. An explicit `"active": false` in the same modification removes the registration and keeps the binding.

## Markers with a duplicate marker ID

The game removes named locations by marker ID on every segment. If multiple scene markers use that ID, disabling or rebinding one would remove the other holders' registrations too. In the base-game map, the active speed sign `Speed - Fontana South Curve (3)` and an inactive yard limit share `Mg6m`. Six `Whistle Sign W` markers share `Mkft`.

On the **Object** tab, **Dependencies** gives the shared ID, counts its holders, and explains why some edits are unavailable. For a supported holder, click **Repair duplicate marker ID** or **Set replacement ID on the Connections tab**.

The holder list starts with **This marker**, then the other active holders, followed by inactive ones. It shows each holder's scene, path, activity, and any registrations for that ID. A registration without a scene marker owner has its own entry. An unloaded scene marker that still has a registration also counts as a holder.

While the ID is shared, Scene Patcher refuses those edits that would rewrite registrations for any holder. These include an activity change, a new track binding or detach, and following placement.

Generic track markers, mileposts, starter placement markers, and crossing pads can take replacement IDs when they meet their family's requirements. To change a holder that keeps the shared ID, give every other holder its own replacement ID first. The editor records those prerequisites in `dependsOn`. Once a marker has its own ID, the duplicate ID no longer blocks its edits and the other holders keep their registrations. See [repair a duplicate marker ID](repairing-duplicate-marker-ids.md).

An enabled holder that can take a replacement ID shows the duplicate ID under **Detected problems**. Unsupported holders and inactive holders show the dependency explanation.

The footer shows the refusal under the relevant action group, such as **Activity**. It gives the action, the duplicate marker ID, and the activity of each holder. It lists the inspected marker first and inactive holders last. The refusal leaves the scene, scene patch file, and holders' registrations as they were.

Repair the duplicate ID first. A reload registers the same IDs again, and choosing a different track still requires the game to remove registrations by ID.

You can still edit fixed placement when it leaves the marker registration alone. If a map label below the marker has a cached track group different from the one at its location, updating it would rewrite the registration and the patcher refuses the placement. The patcher accepts a value that leaves the marker as it is, such as `"active": false` on an inactive marker.

## Write the binding by hand

Copy the identity with **Copy ID** in the command band and add a modification to the `modifications` object of `Data/scene-patches.json`, under a key of your choice, as described in [scene patch file v1](scene-patch-file-v1.md):

```json
"bind-station-1": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Large Scenery/Ela/Signs/Station Sign (1)",
    "component": "Track.TrackMarker",
    "structure": "track-marker-v1"
  },
  "relationships": {
    "trackMarker": { "segment": "S9sc", "end": "a", "distance": 225.6681 }
  },
  "dependsOn": []
}
```

Replace the `trackMarker` value with `{ "detach": true }` to detach the marker. Add `placement` or `active` to the same modification to change those as well.

## Repair feedback in the native map editor

If Scene Patcher refuses a binding edit, check the feedback beside the binding controls. Refresh the inventory and inspect the marker again before retrying, especially after **Undo**, **Redo**, or a native edit. The editor protects unknown or changed definitions.

When the map loads, the game checks every track marker and warns in its **Log** window about a marker that isn't on the track. If an applicable scene patch file changes a marker with a broken binding, or an object above it in the hierarchy, Scene Patcher puts off that check until it has applied all scene patch files. This holds for every object with a track marker, such as signs, mileposts, crossing pads, and starter placement markers.

The game doesn't warn about a marker that is then on the track, that a modification detached, or that a modification disabled directly or through an object above it. For any other marker, for example because the patcher refused the modification, the game's check runs and its warning appears. Scene Patcher doesn't put off the check of a marker that no scene patch file changes.

Use the native Map Editor to recover files with unknown content or format problems. Players can report these problems without creating or editing JSON.

Click **Remove modification** in the footer to restore the underlying binding, even if its original track is missing. For an active marker, the game reports the broken reference again. **Undo** restores the repaired binding and registration, and clears only the unchanged warning from restoring the old binding. **Redo** restores the broken binding and its warning. If the scene patch file has multiple modifications for the marker, combine them before editing or removing it in the Map Editor.

## Limits

Automated tests use a controlled track graph outside Railroader. They cover setting, replacing, detaching, and omitting bindings, refusals for missing or ambiguous segments and out-of-range distances, dependency isolation, restoration, guarded retry, Undo, Redo, removal, and reload. Duplicate ID tests cover holder listings, refusals, and retained registrations for two or three holders, including a holder whose activity follows a track group, crossing pads, and an unloaded holder. One native journey on Railroader with patcher commit `c4b6cb9` inspected the `Mg6m` pair and the six `Mkft` holders, one of them inactive through an inactive parent, and saw Enable and a rebind of the yard limit and a Disable of a whistle sign refused while every holder's registration stayed the same. That journey used the earlier wording of the explanation.

As the game's code shows, writing a stored track location and changing the named location are separate operations. Scene Patcher adds or removes the registration the same way the marker does when enabled or disabled.

An in-game test in Railroader 0.6.2 with patcher source `a59b8d9` edited yard limit Mkwd in a test mod and used four inherited signs as controls. Set, replacement, detachment, refusal of a missing segment and of a distance beyond the segment, a placement change, native Undo and Redo, clearing the mod's binding, physical snap, Save, native map editor reload, and removal behaved as described above. In each bound state, the game registered exactly one named location under the marker's ID, it belonged to the marker, and looking up the marker by ID returned that location. A detached marker had no named location, and the controls kept their bindings, registrations, and placements. That journey did not cover a completed transform-gizmo placement of a bound marker, which it refused as a changed target, a map-label refresh, because no admitted sign has a registered map label, or a second application within one load. It covers that marker, build and fixture only.

The game reads a Generic marker's binding in these places:

- Track scripts look up the named location for a marker ID and fall back to the marker's stored location.
- The map dims a label below a marker by the track group of the marker's location, cached when the label registers. The patcher refreshes that cache.
- A new-game car placement reads its marker's location when the setup runs. Such a marker is a starter placement marker with its own family; see [starter placement markers](inspect-scene-objects.md#starter-placement-markers).
- The flare and planner queries read registrations of their own marker types, not of Generic markers.
- `Track.TrackRelativePosition` moves its object only when its relative placement is configured again. In the game, map objects do that, not the inherited scene signs.

The inherited Generic signs in the research inventory are the whistle signs M5pp near Sylva and Mm8w at `World/Large Scenery/Ela/Crossing Unprotected - Bryson Everett/Whistle Sign E`, the speed sign Mwp1 at `World/Large Scenery/Alarka Signs/Speed Sign`, the yard limit Mkwd at `World/Large Scenery/Alarka Signs/Yard Limit`, and the station sign Mi4f at `World/Large Scenery/Ela/Signs/Station Sign (1)`. In that journey's inventory, M5pp, Mm8w, Mkwd, and Mi4f carried `track-marker-v1`; Mwp1's activity follows its track group, so that patcher version refused it. Patcher 0.5.0 admits it with its group subscription. Only Mkwd was edited; the other admitted signs are unverified after a binding edit, a Save, and a reload. Segment IDs are unique keys of the loaded track graph, so the game itself has no ambiguous segment target. The ambiguity refusal guards the scene patch file contract.

A rebind leaves a track-relative object's position in place without rerunning terrain snap. If a track group controls its activity, the rebind moves its subscription and preserves an explicit disable. Multiplayer remains untested.
