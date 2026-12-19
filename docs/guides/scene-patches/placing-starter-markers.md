<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Place a starter placement marker on the track

Use a starter placement marker to choose where a car cut appears in a new company game. A new-game car placement reads one marker's track location. The cut starts at that track point and extends back toward the segment end from which you measure the distance. See [starter placement markers](inspect-scene-objects.md#starter-placement-markers) to find a marker.

You can set the track location, choose whether the cars start derailed, or do both. These edits require patcher 0.5.0 or later. The setup still chooses the cars and loads. It uses the marker's track location regardless of where the marker object stands.

## What the patcher checks first

At the start of a new company game, the setup places its car cuts in order. When a cut doesn't fit, the setup stops before placing any later cuts. The patcher refuses a track location edit if:

- No segment has the requested ID, or several segments share it. The message names the segment.
- The distance lies outside the segment. The message gives the distance and the segment's length.
- The cut fails the game's placement rule or blocks a later cut that would otherwise fit. The message names the car placement, lists its cars and length, and gives the reason. For example, it can show `Not enough track.`, `Track not available.`, `Switch lined against.`, or name the earlier cut that blocks it.
- No new-game car placement in an active setup uses the marker, or more than one does. The patcher needs exactly one.
- The edit would detach the marker from the track. The setup needs its location to place the cut.
- Another scene marker holds the same marker ID. Removing a registration by ID affects all holders. The message lists the duplicate ID and its holders. See [repair, replace, or detach a track-marker binding](repairing-track-bindings.md).

The game checks the cut's front, then checks points every 1.5 m toward the back, and finally checks the back. The length includes gaps between cars and a steam locomotive's tender. For lengths that are exact multiples of 1.5 m, the game checks its last step twice and skips the back end. The patcher follows the same rule.

Track must be available at every checked point and continue to the back of the cut. A switch lined against the cut or an earlier car within 0.75 m of a checked point blocks placement.

The patcher uses the locations in the same scene patch file when it checks other cuts during editing or at load. Two cuts can swap places in a file. To swap them in the editor, move one cut clear first, then move the other into its old place.

If another placement has an unrelated failure, such as a missing segment, fix it separately. The check uses the current track groups and switch positions. Before testing a new company game, save that map data.

## Place the marker in the native map editor

1. Open **Scene Patcher**, click **Refresh**, and select the marker under **Starter placement**. A gold point marks the front of the cut and a gold ribbon shows where the rest of the cut extends.
2. On the **Connections** tab, under **Place on the track**, click **Segment**. Click the track where the front of the cut should stand. Check the candidate in the footer and click **Confirm**. The **Track location (m)** fields show the segment, end `a`, and the distance from that end to the clicked point.
3. To reverse the cut's direction, set **End** to `b` and adjust **Distance** to count from that end. You can also enter the segment, end, and distance by hand.
4. Click **Set**. If the patcher refuses the edit, read the reason in the footer. The marker keeps its previous track location.

When the edit succeeds, the patcher registers the marker at the new location and moves the gold point and ribbon there. The **Changes** tab shows both locations. The edit takes one native Undo step.

**Detach** stays unavailable because the setup needs the marker's track location. To edit the marker object itself, use **Move**, **Rotate**, or **Follow** on **Placement**, or **Disable** or **Enable** on **Object**. Only the track location decides where the cars start.

## Choose whether the cars start as a wreck

1. Select the marker and open the **Connections** tab.
2. Under **Starting cars**, check **Start derailed**. It shows the setup's wreck setting or this mod's value if you changed it.
3. Select the checkbox to make the cut a wreck. Clear it to start the cars on the track.

The footer reports the result. The **Changes** tab shows the old and new settings, for example `Start derailed: from No to Yes`. The **Used by** lines show the updated setting. The edit takes one native Undo step and keeps the track location. Setting a track location keeps the wreck setting.

You can also use the **Start derailed** [guided task](completing-guided-tasks.md). Both forms require the patcher to read the new-game setups and find exactly one new-game car placement in an active setup that uses the marker. If the action is unavailable, the tooltip gives the reason after `Unavailable:`. The patcher checks again before it applies the change.

## Undo, clear and remove

- Use native **Undo** and **Redo** to restore or reapply the track location and registration, or the wreck setting. The title, unsaved-change state, and **Save** button update.
- To clear this mod's track location, click **Clear location** on **Connections** or set the marker to the map's track location. This keeps any wreck setting in the modification.
- To clear this mod's wreck setting, return **Start derailed** to the value the cut has without this mod. This keeps any track location in the modification.
- To clear the entire modification, click **Remove modification**. The patcher uses the loaded map and applicable mod values to restore the marker's track location and the cut's wreck setting.

If clearing one setting leaves nothing in the modification, the patcher removes the entry. If an edit fails after changes begin, it attempts to restore the previous wreck setting, stored track location, and named location. If it can't verify restoration, the patcher reports incomplete cleanup. Click **Recheck** or reload the world before making further edits. **Recheck** requires the named location to match the stored track location.

## Save and play

Click native **Save** to write the modification to `Data/scene-patches.json`. Save keeps format version 1 and raises the patcher dependency to 0.5.0 in `Info.json`. Any stricter compatible constraint stays in place.

Start a new company game to test the change. The patcher applies the track location and wreck setting before the setup places its cars. The same placement checks run at load. If a location fails, the patcher warns and skips that modification. Other modifications without a dependency on it can still apply. The game places no new starting cars when you load an existing save.

## Write the starter placement marker by hand

Click **Copy ID** in the command band to copy the identity. Add a modification under a key of your choice, as described in [scene patch file v1](scene-patch-file-v1.md#starter-placement):

```json
"starter-ewh-int2": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "Setups/Starter Equipment Setup/starter-ewh-int2",
    "component": "Track.TrackMarker",
    "structure": "starter-placement-v1"
  },
  "starterPlacement": {
    "setup": "ewh-steam",
    "track": { "segment": "Stky030z8", "end": "b", "distance": 45 },
    "wreck": false
  },
  "dependsOn": []
}
```

For `setup`, copy the setup identifier from **Used by** on the **Object** tab. Replace the sample track location with one where the cut fits, or omit `track` to keep the map's location. Omit `wreck` to keep the map's wreck setting. Use `true` for a wreck or `false` for cars on the track.

You can also set `placement` or `active` on the marker object, with or without `starterPlacement`. Only the track location controls where the cars start. See the [starter placement marker reference](scene-patch-file-v1.md#starter-placement-marker).

## Limits

Automated tests use a controlled setup and track. They cover explicit and omitted track locations, detach refusal, missing and ambiguous segments, distances outside a segment, and cuts that run out of track, reach unavailable track, cross a switch lined against them, or collide with another cut. They cover markers with no car placement or several, repeated application, failure restoration, guarded retry, Undo, Redo, clear, removal, and canonical Save. Wreck tests cover omitted, on, and off settings and the refusal for markers without exactly one car placement.

The patcher checks an earlier cut as one continuous body, half a car's width on either side of the track. It counts gaps between cars as blocked. The game checks individual cars.

Start a new company game to verify the patched location, direction, and wreck setting in Railroader. That check covers the tested build, setup, and cut. Multiplayer still needs testing.
