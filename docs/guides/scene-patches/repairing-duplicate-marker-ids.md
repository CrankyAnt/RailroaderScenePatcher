<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Repair a duplicate marker ID

Give a scene marker its own ID if it shares a marker ID with another scene marker. The game removes registrations by marker ID, so an activity change, a rebind, or following placement can affect all holders of a shared ID. A replacement ID lets you edit one marker while preserving the other holders' registrations. The marker stays in place. You need Scene Patcher 0.5.0 or later.

For the checks in Railroader 0.6.3 on `Mg6m` and `Mkft`, see [limits](#limits).

## When to use it

Two examples of shared marker IDs on the base-game map are `Mg6m` and `Mkft`.

- `Mg6m` belongs to the active speed sign `Speed - Fontana South Curve (3)` and an inactive yard limit.
- `Mkft` belongs to multiple `Whistle Sign W` markers.

An enabled marker that supports replacement IDs shows the duplicate ID and the number of other holders under **Detected problems**. If an edit such as **Enable**, a new track location, or **Follow** would affect registrations for a shared ID, the refusal lists the ID, its holders, and their activity.

Under **Dependencies** on the **Object** tab, check which markers hold the duplicate ID. A signal can appear there when it shares the ID. The inventory offers the repair on supported Generic track markers, mileposts, starter placement markers, and crossing pads. If one of these is inactive, read the dependency explanation and click **Repair duplicate marker ID** or **Set replacement ID on the Connections tab** to repair it. The inactive marker still needs the ID repair before an activity, binding, or following placement edit.

Each repair sets one ID on one marker. To edit a holder that keeps the shared ID, give the others unique replacement IDs first. See [order a holder that keeps the shared ID](#order-a-holder-that-keeps-the-shared-id).

## Give a replacement ID in the inspector

1. Open **Scene Patcher**, click **Refresh** in the command band, and select the row of the marker you want to change in the outliner.
1. Open **Replacement ID** on the **Connections** tab. From the **Object** tab, you can click **Set replacement ID on the Connections tab** below **Detected problems** to get there. **Also using** shows the underlying ID and the other holders. To repair another holder, click **Select** beside its name. Scene Patcher opens that marker's **Connections** tab and closes any open coverage or equipment form.
1. Enter an unused **Replacement ID** or click **Generate** to fill it with a random unused ID, such as `SP_Mk3x9qa`. You can edit the generated ID. The prefix before the underscore is `SP` by default and the rest follows the style of the game's marker IDs. See [Use your own ID prefix](#use-your-own-id-prefix). **Generate** checks scene markers, game registrations, map objects, and applicable loaded scene patch files, including unsaved edits in the active file. Enter at least one character, with no spaces at either end or a reserved prefix such as `passengerStop:` or `flare:`.
1. Click **Set replacement ID**. The result appears in the footer's message area under **Replacement ID**.
1. To edit activity, click **Enable** or **Disable** on the **Object** tab. To edit the track location, enter it on the **Connections** tab and click **Set**. The other holders keep their registrations.

If **Generate** can't find an unused ID, it leaves the field as it was. Check **Replacement ID** in the footer for the reason. For example, the game may still be loading the map objects. When you can't edit the field, the **Generate** tooltip explains why generation is also unavailable.

If **Set replacement ID** is unavailable, check its tooltip. Enter a different ID with at least one non-space character, no leading or trailing spaces, and no reserved prefix.

The **Replacement ID** section is available when a supported scene marker shares its underlying ID or this mod already sets a replacement ID.

After you click **Set replacement ID**, **Still using** lists the underlying ID and the markers that keep it. The selected marker has a unique ID and its detected problem disappears. If more than one other marker keeps the underlying ID, those markers still share it.

Scene Patcher checks the other holders of the old and new IDs again after **Set replacement ID**, **Undo**, or **Redo**. A holder that now has a unique ID loses its duplicate problem without **Refresh**.

## Use your own ID prefix

IDs from **Generate** and marker IDs from **Duplicate** start with `SP_` until you choose a different prefix. To set your own, edit a generated ID.

1. Click **Generate** beside **Replacement ID**, or select a duplicated marker whose marker ID Scene Patcher generated.
1. In the **Replacement ID** field, replace the part before the underscore with your own prefix, and keep the underscore. For example, change `SP_Mk3x9qa` to `CA_Mk3x9qa`.
1. Click **Set replacement ID**.

After the edit, **Replacement ID** in the footer confirms the prefix, for example `Scene Patcher will generate IDs starting with CA_.` Scene Patcher remembers the last prefix you set and uses it for later IDs after a game restart. To return to the default, set `SP` in a generated ID the same way.

Use unaccented letters (A-Z and a-z) and digits (0-9) in a prefix you want to keep. A prefix with another character, such as a hyphen, space, or `É`, can go in the replacement ID. The footer explains why Scene Patcher didn't remember it. Editing the part after the underscore keeps the remembered prefix.

Scene Patcher writes the prefix to `settings.json` in its mod folder beside **Debug logging**. If it can't save the file, the footer explains why and generated IDs use your prefix only until you close the game.

The marker keeps its track binding after the ID repair. If an enabled marker has a missing segment, the problem names the old ID and the missing segment. An enabled crossing pad without a binding is a problem too. A Generic track marker or milepost can work without one. Click **Repair with guided task**, or set an existing track on the **Connections** tab. See [repairing track bindings](repairing-track-bindings.md).

## Give a replacement ID with a guided task

Use this route to have every step of the change checked in a single guided task.

1. Click **Guided** beside the object's name. On the **Object** tab of a supported marker that shares an ID, you can also click **Repair duplicate marker ID** below **Detected problems**. That button and **Set replacement ID on the Connections tab** are available for active and inactive holders.

   After a repair, **Repair duplicate marker ID** stays visible but unavailable. Its tooltip names the replacement ID when it can. To change or clear the new ID, click **Set replacement ID on the Connections tab**. If **Replacement ID** is unavailable, check the button's tooltip for the reason.
1. In **Target**, select **Set replacement ID** in the task list.
1. In **Values**, click **Generate** or enter an unused ID in the **Replacement ID** field. The field shows the same instruction as on the **Connections** tab and uses the same checks as **Set replacement ID**.
1. Click **Next**. In **Review**, check the proposed **Replacement ID**. Review checks scene markers and map objects, as **Apply** does. If an ID is in use, it names the marker or map object that uses it. It also shows that this task leaves placement, activity, track binding, and the other holders' registrations as they are.
1. Click **Apply** in the footer. Then click **Back to inspector**, or **Another guided task** to repair the next holder.

To enable or rebind the marker after repairing the ID, use a separate task or the inspector.

## Order a holder that keeps the shared ID

Before changing activity, track binding, or following placement for a marker that keeps the shared ID, give every other holder a replacement ID. Set those IDs in the inspector or in the file so the edit can't remove the other holders' registrations.

When you edit a holder's activity, binding, or following placement, Scene Patcher looks for replacement IDs for the other holders in the same file. It adds their modification IDs to `dependsOn` so the replacements apply first, regardless of key order. Fixed placement also needs these dependencies if a map label below the holder has a cached track group different from the one at its location. In that case, the placement edit rewrites its registration.

If a modification stops setting these values or gives the holder its own replacement ID, the editor removes the dependencies it added and keeps the others. It checks only the file you're editing.

If you edit the file by hand, include the ID of each prerequisite modification in `dependsOn` for the holder that keeps the shared ID.

```json
"repair-yard-limit": {
  "target": {
    "scene": "<scene from the inspected identity of the yard limit>",
    "path": "<path from the inspected identity of the yard limit>",
    "component": "Track.TrackMarker",
    "structure": "track-marker-v1"
  },
  "markerId": "Mg6m-yard",
  "active": true,
  "dependsOn": []
},
"keep-speed-sign-on-track": {
  "target": {
    "scene": "<scene from the inspected identity of the speed sign>",
    "path": "<path from the inspected identity of the speed sign>",
    "component": "Track.TrackMarker",
    "structure": "track-marker-v1"
  },
  "relationships": {
    "trackMarker": { "segment": "pi3pzp", "end": "a", "distance": 3 }
  },
  "active": true,
  "dependsOn": ["repair-yard-limit"]
}
```

Use a track location on your map in place of the example segment, end, and distance. A marker that receives a replacement ID needs no dependency on its own modification. The same rule applies to three or more holders. List the IDs of the changes that give the other holders replacement IDs.

## Clear the ID, remove the modification and undo

- In **Replacement ID**, click **Clear replacement ID** to restore the marker's underlying ID. If it's unavailable, the tooltip gives the edit restriction first or says the mod sets no replacement ID.
- If another marker holds the underlying ID and this modification still sets activity, track binding, or following placement, clear those settings first or click **Remove modification**.
- If another modification names this one in `dependsOn`, the refusal names the dependent modification. Change or remove it before clearing the ID.
- **Set replacement ID** with the marker's underlying ID returns the marker to that ID, as **Clear replacement ID** does, and is refused for the same two reasons.
- Click **Remove modification** in the footer to restore the marker's underlying ID, track location, activity, and registrations. If another modification names this one in `dependsOn`, the refusal leaves the file as it was and names the modification to change or remove first.
- Native **Undo** returns the effective underlying ID and its registrations. Native **Redo** applies the replacement ID again.
- If an edit fails after changing the ID, Scene Patcher restores the earlier ID and registration. If it can't confirm restoration, the footer reports incomplete cleanup and shows the current and previous IDs. Click **Recheck** and wait for it to succeed, or reload the world before editing the marker again. **Guide** in the footer opens this guide when a marker ID edit fails.

## Write the modification by hand

Click **Copy ID** in the command band to copy the marker's identity. In `Data/scene-patches.json`, add an entry under an ID you choose in `modifications`. See [scene patch file v1](scene-patch-file-v1.md#replacement-id).

```json
"repair-yard-limit": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "<path from the inspected identity>",
    "component": "Track.TrackMarker",
    "structure": "track-marker-v1"
  },
  "markerId": "Mg6m-yard",
  "relationships": {
    "trackMarker": { "segment": "pi3pzp", "end": "a", "distance": 3 }
  },
  "active": true,
  "dependsOn": []
}
```

Use a track location from your map in place of the examples. Choose an ID that no other scene marker, game registration, or map object uses in the loaded map context.

Set `markerId` to change the ID. If you omit it, the marker keeps its ID. **Save** in the Map Editor writes `target` first, followed by `markerId`, `relationships`, `starterPlacement`, `placement`, `dependsOn`, and `active` in that order. It sets the patcher dependency minimum to 0.5.0 or later. For dependencies between modifications, see [order a holder that keeps the shared ID](#order-a-holder-that-keeps-the-shared-id).

## Rules and refusals

Scene Patcher checks these rules before changing the marker or its registrations.

- Use a supported Generic track marker, milepost, starter placement marker, or crossing pad marker.
- Use a string with at least one non-space character and no leading or trailing whitespace. An ID with a space at either end can look like another ID. `null` is invalid.
- Choose an ID without `passengerStop:` or `flare:` at the start. The game reserves those prefixes for its own track registrations.
- Choose an ID that is unused in the loaded map context. If another scene marker, graph registration, or map object uses it, the refusal identifies that owner. If the game hasn't loaded the map object manager, try again after the map has loaded.
- Use the replacement ID once in your scene patch file. If two modifications use the same new ID, both fail. If applicable loaded scene patch files declare the same new ID, Scene Patcher refuses every declaration and the Player log names the ID and mods in one warning. Other modifications still apply.
- A modification applies the new ID before binding, following placement, or activity. The same modification can set any of those values after the repair. If the active marker has a binding that resolves, its registration moves to the new ID. The other holders keep their registrations.
- In the editor, **Replacement ID** is available for a supported scene marker that shares its underlying ID or already has a replacement ID from this modification.

## Limits

- Tests in Railroader 0.6.3 checked that the repaired marker registers under the new ID and others keep the old ID. **Undo**, **Redo**, Save, and reload gave the expected registrations. Removing the modification restored the marker's earlier registration. Following placement of a repaired marker and multiplayer remain unverified in Railroader.
- Lua scripts, including calls to `NativeTrack.GetMarkerLocation`, and third-party mods can look up a marker by ID. Scene Patcher doesn't check these lookups.
- Map object IDs come from the game's map object manager for the loaded map context. While the manager is not loaded, the patcher refuses every replacement ID.
- A scene marker that is not loaded but still registers under the shared ID counts as a holder. A repair of another holder does not move its registration.
- Two holders of the same ID on the same segment share one graph key. The holder that does not own that key fails the registration check before its replacement ID can apply. This does not happen for the `Mg6m` or `Mkft` groups in the base-game map.
