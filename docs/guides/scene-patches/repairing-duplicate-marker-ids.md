<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Repair a duplicate marker ID

Give a scene marker a replacement ID to repair a marker ID it shares with another scene marker. The game registers a track marker's location under its marker ID. While two or more scene markers share that ID, changing one removes all their registrations. A replacement ID lets you change one holder's activity, track binding, and following placement while preserving the other holders. Replacement IDs require patcher 0.5.0 or later.

The selected marker receives the replacement ID without moving. The other holders keep their marker ID and registrations.

This guide describes the patcher's behavior based on its code, automated tests, and repairs of `Mg6m` and `Mkft` in Railroader 0.6.3. See [limits](#limits).

## When to use it

Two groups of scene markers in the base-game map share a marker ID:

- The active speed sign `Speed - Fontana South Curve (3)` and an inactive yard limit share `Mg6m`.
- The `Whistle Sign W` markers that use `Mkft`.

Use this guide when either of these is true:

- An enabled supported scene marker shows `Marker ID <id> (ambiguous) is shared with <N> other scene markers. Give one of them a replacement ID to repair it.` For one other marker, the count reads `1 other scene marker`.
- The patcher refuses an edit such as **Enable**, a new track location, or **Follow**. The refusal identifies the duplicate marker ID and lists each holder and its activity. For a supported scene marker, it ends with `Give one of them a replacement ID to repair it.`

The **Dependencies** section on the **Object** tab lists every holder of the duplicate marker ID. Enabled Generic track markers, mileposts, starter placement markers, and crossing pad markers can show this problem. A signal can share the ID and appear in the list. The inventory lists the problem and the repair on the supported marker.

An inactive holder shows no detected problem, but its explanation still ends with `Give one of them a replacement ID to repair it.` On the **Object** tab, you can click **Repair duplicate marker ID** or **Set replacement ID on the Connections tab**. The **Detected problems** section reads `None while this marker is inactive. The patcher refuses changes to its activity, binding, and track-following placement until its duplicate marker ID is repaired.`

Each repair changes one holder, and each replacement ID belongs to one marker. Use a separate replacement ID for every holder you repair. Edits of a holder that keeps the shared ID stay refused until all other holders have their own IDs. To write the file for this case, see [order a holder that keeps the shared ID](#order-a-holder-that-keeps-the-shared-id).

## Give a replacement ID in the inspector

1. Open **Scene Patcher**, click **Refresh** in the command band, and select the row of the marker you want to change in the outliner.
1. On the **Connections** tab, find the **Replacement marker ID** section. From the **Object** tab, click **Set replacement ID on the Connections tab** below the **Detected problems** section to open it. The **Also using** caption gives the underlying ID. The list below it names the other scene markers that use that ID. To give the replacement ID to one of them instead, click **Select** beside its name. The patcher inspects that marker and opens its **Connections** tab. **Select** also closes an open coverage or equipment form.
1. Click **Generate** beside **Replacement ID** or enter an unused ID in that field. **Generate** fills the field with a random ID, such as `SP_Mk3x9qa`, which you can edit. The ID prefix before the underscore shows who added the marker, `SP` by default, and the rest follows the style of the base-game map's own marker IDs. To use your own prefix, see [Use your own ID prefix](#use-your-own-id-prefix). **Generate** checks scene markers, game registrations, map objects in the map context, and IDs declared in applicable loaded scene patch files, including unsaved edits in the active file. The instruction below the field reads `Click Generate or enter an unused ID. Enter at least one character, with no spaces at either end. The prefixes passengerStop: and flare: are reserved.`
1. Click **Set replacement ID**. The result appears in the footer's message area under **Marker ID**.
1. Set the activity or the track location of the marker. Click **Enable** or **Disable** on the **Object** tab, or enter the location and click **Set** at the bottom of the **Connections** tab. The repaired marker accepts these edits. The other holders do not change.

If **Generate** can't find an unused ID, the field keeps its value. Look under **Marker ID** in the footer's message area for the reason. For example, the game may still be loading the map objects. When you can't edit the field, you can't click **Generate** either. Its tooltip gives the same reason.

**Set replacement ID** is unavailable if the field is empty, contains only spaces, already contains the marker's current ID, begins with a reserved prefix, or begins or ends with a space. Its tooltip explains why.

The **Replacement marker ID** section is available when a supported scene marker shares its underlying ID or this mod already sets a replacement ID.

After **Set replacement ID**, the caption above the other holders changes from **Also using** to **Still using** and includes the underlying ID, for example `Still using Mg6m, the underlying ID`. The list names the holders that keep that ID. The selected marker now has a unique replacement ID, so its detected problem disappears. The other holders keep sharing the underlying ID until each has its own.

The patcher checks the other holders of the old and the new ID again right after **Set replacement ID**, and after native **Undo** or **Redo** of it. A holder that no longer shares its ID loses its duplicate problem at once, without **Refresh**.

## Use your own ID prefix

Every ID that **Generate** creates, and every marker ID that a duplicated object gets, starts with the ID prefix and an underscore: `SP_` until you choose your own. To mark the IDs you add with your own prefix, replace it once in a generated ID:

1. Click **Generate** beside **Replacement ID**, or select a duplicated marker whose marker ID Scene Patcher generated.
1. In the **Replacement ID** field, replace the part before the underscore with your own prefix, and keep the underscore. For example, change `SP_Mk3x9qa` to `CA_Mk3x9qa`.
1. Click **Set replacement ID**.

After the edit is applied, the footer's message area under **Marker ID** reads `Later generated IDs start with CA_.` Scene Patcher remembers the prefix, also after you restart the game, and uses it for every later generated ID. The last prefix you used is the one that stays. To return to the default, replace your prefix with `SP` in a generated ID the same way.

An ID prefix can contain only unaccented letters (A-Z and a-z) and digits (0-9). If your prefix contains another character, such as a hyphen, a space, or an accented letter like `É`, Scene Patcher still sets the replacement ID but doesn't remember the prefix, and the message area says why. Changing only the part after the underscore keeps the remembered prefix.

Scene Patcher stores the prefix in `settings.json` in its mod folder, beside the **Debug logging** setting, and leaves every other setting in that file unchanged. If it can't save the file, the message area says so, and generated IDs use your prefix only until you close the game.

The replacement ID doesn't change the marker's track binding. If that binding names a missing segment, the marker shows a separate problem once it's enabled. For example, `Marker ID Mg6m (unverified) was the duplicate ID before the repair. The track binding names Track segment z5w8si (missing). Click Repair with guided task, or set an existing track on the Connections tab.` For a marker without a track binding, the middle sentence reads `The marker has no track binding.` See [repairing track bindings](repairing-track-bindings.md).

## Give a replacement ID with a guided task

Use this route to have every step of the change checked in a single guided task.

1. Click **Guided** beside the object's name. You can also click **Repair duplicate marker ID** on the **Object** tab. For an active or inactive Generic track marker whose explanation names a duplicate marker ID, this button appears below **Detected problems**, beside **Set replacement ID on the Connections tab**. A marker that never shared its ID shows neither button.

   After the repair, both buttons stay visible. **Repair duplicate marker ID** becomes unavailable. Its tooltip names the ID when available, as in `This marker already uses Marker ID <id> as its replacement ID.` You can still click **Set replacement ID on the Connections tab** to change or clear the ID. If the **Replacement marker ID** section is unavailable, the button is unavailable for the same reason.
1. In **Target**, select **Set replacement ID** in the task list.
1. In **Values**, click **Generate** or enter an unused ID in the **Replacement ID** field. The field shows the same instruction as on the **Connections** tab and uses the same checks as **Set replacement ID**.
1. Click **Next**. **Review** checks the ID against the scene markers and map objects, as **Apply** does. An ID that's already in use is refused in **Review**, with the marker or map object that uses it. **Review** shows the proposed **Marker ID**. It lists the settings that stay unchanged: placement, activity, and track binding. Every other holder keeps its registration.
1. Click **Apply** in the footer. Then click **Back to inspector**, or **Another guided task** to repair the next holder.

The task changes only the ID. To enable or rebind the marker, use a separate task or the inspector.

## Order a holder that keeps the shared ID

Before changing the activity, track binding, or following placement of a holder that keeps the shared ID, give every other holder its own replacement ID. Such edits would remove every holder's registration while the ID is shared, so they stay refused. Repair the other holders first, in the inspector or in the file.

The native map editor adds the dependencies for you. When you change a holder's activity, track binding, or following placement, it looks in the same scene patch file for modifications that give the other holders replacement IDs. It adds their keys to `dependsOn` so the replacement IDs apply first on load, regardless of key order. Fixed placement needs the same dependencies if a map label below the holder caches a different track group from the one at its location, because applying that placement rewrites the holder's registration.

The editor removes those keys from `dependsOn` when the holder's modification no longer sets any of these values or gives the holder its own replacement ID. It keeps other `dependsOn` entries. This check covers only modifications in the file being edited.

In a hand-written file, you must name those prerequisites yourself. In the modification that changes the holder, list the key of the modification that gives the other holder its replacement ID:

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

The segment, end, and distance are examples. Use a track location on your map. A modification that sets a replacement ID needs no `dependsOn` for its own holder. For three holders, the same rule applies. Each holder that changes names the keys of the modifications that give the other holders their replacement IDs.

## Clear the ID, remove the modification and undo

- **Clear replacement ID** in the **Replacement marker ID** section removes this mod's replacement ID. The marker returns to its underlying ID. **Clear replacement ID** is disabled with the general edit reason first. Then it is disabled with `This mod sets no replacement ID for this marker, so there is nothing to clear.` when the mod sets none.
- **Clear replacement ID** is refused while the modification still sets **Enable** or **Disable**, a track binding or a following placement, and another scene marker uses the underlying ID. The message reads `Marker ID <id> is also used by <scene/path>, so this marker's activity, binding, and track-following settings need its replacement ID. Clear those settings first, or click Remove modification.`
- **Clear replacement ID** is also refused while another modification names this one in `dependsOn`. The message reads `This marker's replacement ID can't be cleared because <key> names its modification in dependsOn. Another holder's activity, binding, or track-following settings need this ID. Change or remove that modification first.`
- **Set replacement ID** with the marker's underlying ID returns the marker to that ID, as **Clear replacement ID** does, and is refused for the same two reasons.
- **Remove modification** in the footer removes the whole modification from this mod. The marker returns to the underlying ID, track location, and activity of the loaded map, with its registrations. It is refused while another modification names this one in `dependsOn`, with the message `Modification <key> cannot leave the scene patch file because <key> names it in dependsOn. Change or remove that modification first. Nothing was changed`.
- Native **Undo** returns the effective underlying ID and its registrations. Native **Redo** applies the replacement ID again.
- If a change fails after the patcher has changed the ID, the patcher restores the earlier ID and its registration. If it cannot confirm the restoration, the footer reports `failed; cleanup is incomplete` with the line `Marker ID: now <id>, before <id>`. Further edits of that object are blocked until **Recheck** verifies it, or until the world reloads. The **Guide** button in the footer opens this guide for a failed marker ID edit.

## Write the modification by hand

Copy the identity with **Copy ID** in the command band. Add a modification to the `modifications` object of `Data/scene-patches.json`, under a key of your choice, as described in [scene patch file v1](scene-patch-file-v1.md#replacement-id):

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

The segment, end, and distance are examples. Use a track location on your map. Choose an ID that no other scene marker, graph registration of an object that is not a scene marker, or map object in the loaded map context uses.

Without `markerId`, the marker keeps its ID. A modification with `markerId` requires patcher 0.5.0 or later. The native map editor's **Save** writes the members in this order: `target`, `markerId`, `relationships`, `starterPlacement`, `placement`, `dependsOn`, `active`. It also sets the patcher dependency to 0.5.0 or later for such a file. For the dependent modifications, see [order a holder that keeps the shared ID](#order-a-holder-that-keeps-the-shared-id).

## Rules and refusals

Before changing anything, the patcher checks the following rules. A refusal leaves the marker and its registrations unchanged.

- **Target.** Generic track markers, mileposts, starter placement markers, and crossing pad markers can take a replacement ID. Other targets refuse the modification.
- **Empty and invalid values.** The patcher refuses an empty or whitespace-only ID and any value that isn't a string, including `null`. It also refuses an ID that begins or ends with a space because it would look like another ID.
- **Reserved prefixes.** An ID that begins with `passengerStop:` or `flare:` is refused. The game uses these prefixes for its own track registrations.
- **Uniqueness.** The ID must not be used by another scene marker, by a graph registration of an object that is not a scene marker, or by a map object of the loaded map context. The refusal names the user, for example `Replacement ID <id> is already used by the scene marker <scene/path>. Choose an ID that no other scene marker uses.`
- **Map objects not loaded.** When the game has not loaded the map object manager, every replacement ID is refused with `The game hasn't loaded the map objects in the map context, so replacement ID <id> couldn't be checked against them. Try again after the map has loaded.` The patcher does not treat an unchecked ID as free.
- **Multiple scene patch files.** If applicable loaded scene patch files declare the same new ID, the patcher refuses every declaration before any can apply. The Player log names the ID and the mods in one warning. The files' other modifications still apply.
- **One scene patch file.** If two modifications of one scene patch file give the same ID, both fail with `Replacement ID <id> is used by more than one modification; a replacement ID names one marker in its scene patch file`.
- **Order within a modification.** The replacement ID applies before the marker's track binding, its following placement, and its activity. One modification can therefore give the ID and then enable, rebind, or make the marker follow a track. Without the ID, the game-registration rule refuses that edit for a holder of a duplicate marker ID.
- **Other holders.** If the marker is active and its binding resolves, its registration moves to the new ID. Every other holder of the old ID keeps its registration.
- **Editing.** The **Replacement marker ID** section is available for a supported scene marker if another scene marker shares its underlying ID or if its modification already sets a replacement ID.

## Limits

- In Railroader 0.6.3, a repaired marker registers under its replacement ID, while the other holders keep their registrations under the old ID. This remains true after **Undo**, **Redo**, Save, and a world reload. Removing the modification returns the marker to its registration before the repair. A following placement of a repaired marker and multiplayer haven't been verified in Railroader.
- The patcher doesn't check Lua scripts that look up a marker by ID, such as scripts that call `NativeTrack.GetMarkerLocation`. It doesn't check third-party mods that look up a marker by ID either.
- Map object IDs come from the game's map object manager for the loaded map context. While the manager is not loaded, the patcher refuses every replacement ID.
- A scene marker that is not loaded but still registers under the shared ID counts as a holder. A repair of another holder does not move its registration.
- Two holders of the same ID on the same segment share one graph key. The holder that does not own that key fails the registration check before its replacement ID can apply. This does not happen for the `Mg6m` or `Mkft` groups in the base-game map.
