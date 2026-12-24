<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Scene patch file v1

Each supplying mod keeps one version 1 scene patch file at `Data/scene-patches.json`. The file uses strict UTF-8 and can start with a byte-order mark. In the native map editor, **Save** writes the file for the edited mod. In play, the patcher reads it. See [Write a scene patch file](writing-scene-patch-files.md) or [the modder manual](modder-manual.md) for editing instructions.

The supported objects and edits are listed below. Follow the links for editing instructions.

- Location signs ([move a location sign with its terrain effects](moving-location-signs.md)).
- The Ela bridge and its colliders ([move or disable a bridge with its collision](placing-bridges.md)).
- Groups ([move or disable a group and its parts](moving-scene-objects.md)).
- Parts ([move or disable a single part](moving-scene-objects.md#move-or-disable-a-single-part)).
- Generic track markers ([repair, replace, or detach a track binding](repairing-track-bindings.md) and [give a marker a replacement ID](repairing-duplicate-marker-ids.md)).
- Crossing pads ([rebind a crossing pad and regenerate its geometry](rebinding-crossing-pads.md)).
- Mileposts ([reposition a milepost](repositioning-mileposts.md)).
- Rail bridge construction controllers ([repair construction segments](repairing-construction-segments.md)).
- Crossing coverage ([correct the detection coverage of an existing crossing](correcting-crossing-coverage.md) and [add detection for extra tracks at an existing crossing](adding-crossing-detection.md)).
- Crossing bell sounds ([choose a crossing bell sound](correcting-crossing-coverage.md#choose-the-crossing-bell-sound)).
- Crossing masts and bells ([duplicate a crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast) or [move and disable existing equipment](moving-crossing-equipment.md)).
- Starter placements ([place a starter placement marker on the track](placing-starter-markers.md)).
- Player spawn points ([move player spawn points](moving-spawn-points.md)).
- Station map icons ([move or disable a station map icon](moving-station-map-icons.md)).
- Mod objects ([duplicate a scene object](duplicating-scene-objects.md)).

[Current native targets](#current-native-targets) lists the requirements for each target. The patcher checks the game functions it needs for each capability.

## Scene patch file fields

| Field | Type | Requirement |
| --- | --- | --- |
| `formatVersion` | integer | Required. Must be `1`. The patcher checks the version first. If the check fails, the patcher skips every modification and protects the file from overwrite. |
| `sourceMap` | object | Required. Must contain `mapId`. |
| `sourceMap.mapId` | string | Required and non-empty. It must identify the selected map definition or one of its resolved map layers. |
| `modifications` | object | Required. An object keyed by modification ID. Each key is non-empty and not only whitespace, and each value is an object. |

The parser rejects the whole scene patch file if a property name repeats in any object, at any depth. This includes repeated modification keys, circuit IDs, and addition IDs.

The patcher checks `sourceMap.mapId` before resolving targets. It skips the file unless the ID matches the selected map definition or one of its resolved map layers. A map patch qualifies as neither, even when you edit that map patch in the native map editor. The diagnosis names the bottom map layer to use.

When **Save** creates a scene patch file, it uses the edited map definition's bottom map layer as the scene target map. That includes layers inherited through other layers. An unlayered map uses its own definition. For a map patch, Save uses the bottom map layer of its patch target.

For example, a map definition that builds on `rr/bushnell-whittier` gets a file that names `rr/bushnell-whittier`. That file applies to a save of the base-game map, where the mod's native changes arrive through its map-changing script or map patch even though the mod's own map definition is not loaded. It also applies to every layered map that builds on the base-game map, including the mod's own map.

Save keeps the scene target map in an existing file. To limit your scene patch to your own map and maps that build on it, set `sourceMap.mapId` to your map definition's ID by hand. **Copy ID** copies the scene target map for the edited mod, or the ID that **Save** would write for a new file. If the editor can't read the file, the tooltip on **Copy ID** explains why the button is unavailable.

## Modification fields

The key in `modifications` is the modification ID. An `id` member inside a modification makes it unsupported. The diagnosis names the key and explains where the ID belongs. The patcher preserves the modification and applies the others.

| Field | Type | Requirement |
| --- | --- | --- |
| `target` | object | Required. Include `scene`, `path`, and `component`. If you include `structure`, use a string. The optional key `padMarkerId` is a non-empty string that identifies a crossbuck or a whole crossing without signals at a shared hierarchy path. See [Objects that share a hierarchy path](#objects-that-share-a-hierarchy-path) for all three optional keys. |
| `source` | object | Optional. Names the scene object the patcher uses to build a mod object. Use the `target` format. A mod object requires `placement` and patcher 0.5.0 or later. See [Mod objects](#mod-objects). |
| `destinationController` | object | Required for a duplicated crossing mast. Use the `target` format to identify the mast's crossing controller. |
| `teleportName` | string | Optional. The teleport name of a duplicated spawn point: its object name in the game. Allowed only in the modification of a mod object made from a spawn point. Requires patcher 0.5.0 or later; see [Mod objects](#mod-objects). |
| `markerId` | string | Optional. Sets a replacement ID for a supported scene marker or a marker ID for a mod object that's a scene marker. Requires patcher 0.5.0 or later. See Replacement ID below and [Mod objects](#mod-objects). |
| `partMarkerIds` | array | Optional, in a mod object only. The marker IDs of the crossing pads of a duplicated crossing; see [Mod objects](#mod-objects). |
| `partTrackLocations` | array | Optional for a mod object made from a crossing. Lists the pads' starting track locations in the same order as `partMarkerIds`. |
| `placement` | object | Optional. A fixed placement contains `mode`, `position`, and `rotation`. If the part can join or leave a group, it can also contain `separatePart`. A following placement contains `mode`, `anchor`, `offset`, and `rotation`, and can also contain `lastPlace`. See Placement below. |
| `active` | boolean | Optional. `false` disables the object, `true` enables it. Generic activity requires patcher 0.2.0 or later; track-marker activity requires 0.5.0 or later. |
| `relationships` | object | Optional. Explicit relationship settings; see Relationships below. Requires patcher 0.5.0 or later. |
| `starterPlacement` | object | Optional. Sets a starter placement marker's track location, whether its starting cars are a wreck, or both. See Starter placement below. Requires patcher 0.5.0 or later. |
| `padLength` | number | Optional. Sets a crossing pad's total length along its track in meters. Must be positive and finite. Requires patcher 0.5.0 or later. |
| `dependsOn` | array of strings | Required. Each value names another modification in the same scene patch file. |

The `target` object accepts only `scene`, `path`, `component`, and the optional members `structure`, `padMarkerId`, `markerId`, and `mapPosition`. The required strings must be non-empty. If you include `padMarkerId` or `markerId`, it must also be non-empty. The patcher rejects a target with more than one of `padMarkerId`, `markerId`, and `mapPosition`. `path` is always the object's hierarchy path.

The target must resolve to one object. If it doesn't match, compare `scene`, `path`, and `component` with **Identity** on the intended object's **Object** tab. Correct `target` or remove the modification. If several objects match, use a more specific path or component, or add a supported key.

### Objects that share a hierarchy path

Some objects have the same hierarchy path and component as another loaded object. For example, the map places a `Loc:` board at each end of a place, and it has two `World/Signs/Speed - Alarka Branch` signs. Add a key beside the path to identify one of them:

- `markerId`: the marker ID the game gave an object with a track marker, such as a Generic track marker or crossing pad. A replacement ID set by a modification doesn't change this key.
- `mapPosition`: for any other object, the map x and z coordinates where the game placed it, in meters. For example, `[-30354.46, -20284.0]`. The object's original x and z coordinates must each be within 0.05 m of the value in the key. The patcher doesn't substitute the nearest object.

If a crossbuck or a whole crossing without signals shares its path, use its crossing pad's marker ID as `padMarkerId`. See [Group](#scene-object) for crossbucks and [Crossing without signals](#crossing-without-signals) for whole crossings. The native map editor writes no key when the path and component identify the object uniquely.

A key that matches no object at the path fails the modification with `This target doesn't match any object in the loaded map.` A key that matches multiple objects fails it with `This target matches more than one object in the loaded map.` Without a key, a shared path matches every object there, so the modification fails as ambiguous. If a game update moves an object named by `mapPosition`, the modification also fails. Other modifications still apply.

```json
"target": {
  "scene": "<scene from the inspected identity>",
  "path": "World/Signs/Loc: Andrews",
  "component": "Helpers.Culling.RendererCuller",
  "structure": "location-sign-v1",
  "mapPosition": [-30354.46, -20284.0]
}
```

Use `scene-object-v1`, `child-object-v1`, and `location-sign-v1` in place of `baked-scenery-group-v1`, `baked-scenery-part-v1`, and `independent-board-v1`, respectively. An old structure ID matches no target and fails that modification. Independent modifications still apply. The patcher leaves the file as written.

The patcher runs each modification after those named in its `dependsOn`. Where `dependsOn` specifies no order, the patcher runs modifications in ordinal key order. It counts a repeated dependency once. If a dependency fails, the patcher skips the modifications that depend on it. File order has no effect.

In the native map editor, an edit, Undo, or Redo cannot remove a modification while another modification names it in `dependsOn`. The refusal names those modifications. You also cannot edit a modification that does not take effect because a dependency is missing, fails, or forms a cycle. The refusal gives the reason.

A modification sets the desired state of one object. Include at least one of `markerId`, `placement`, `active`, `relationships`, `starterPlacement`, or `padLength`. For any member you omit, this mod leaves that part of the object's state as it is. The patcher applies an explicit `active` value every time it applies the file. If the game later activates an object that the file disables, the next application disables it again. Patcher 0.1.0 rejects a modification that contains `active`. The dependency minimum below prevents that combination.

The [scene object inventory](inspect-scene-objects.md) gives you the identity and placement of a loaded object. An inspection-only object has no supported edit. Before each modification, the patcher checks the object and loaded map again. If the target is missing, ambiguous, or replaced, the modification fails. An editing integration can use an in-memory token to attach its inspected observations to a complete file edit. The token stays in memory.

[World selection](select-world-targets.md) confirms the object for the `target` fields. Confirming a track or node choice stores its native ID and map context in the editing session. A pending or confirmed choice enters the scene patch file only as part of an applied edit that you save.

### Mod objects

A mod object is a new object that a mod makes from a scene object in the map. Its modification has a `source` alongside its `target`:

```json
"mod-object-alarka-jct-station": {
  "target": { "scene": "BushnellWhittier-MapManager", "path": "World/Large Scenery/Alarka Jct/Alarka Jct Station [mod object author:pack mod-object-alarka-jct-station]", "component": "UnityEngine.Transform", "structure": "scene-object-v1" },
  "source": { "scene": "BushnellWhittier-MapManager", "path": "World/Large Scenery/Alarka Jct/Alarka Jct Station", "component": "UnityEngine.Transform", "structure": "scene-object-v1", "build": "v1:12:3f9c0d6a51e2b7c48d0e1f2a3b4c5d6e" },
  "placement": { "mode": "fixed", "position": [4493.0, 12.0, 5415.0], "rotation": [0.0, 0.0, 0.0, 1.0] },
  "dependsOn": []
}
```

- The modification key is the mod object's ID. The mod assigns the ID, which identifies one mod object in that mod's scene patch file.
- `source` names the original scene object used to build the mod object. It accepts the same members as `target`, including a key when objects share a path. The patcher reads the source but doesn't change it.
- `source.build` is optional. It is a non-empty string that identifies the original's model and build. The native map editor writes it when you place the mod object. It covers the original and its parts in hierarchy order, including their components, meshes, and materials. It doesn't include object names. Don't write or edit this value by hand.
- `target` names the mod object. Leave out the key and use the source's `scene`, `component`, and `structure`, with two exceptions. For a part, the target uses `scene-object-v1` and the source keeps `child-object-v1`. For a crossing mast, use the destination controller's scene.

  The native map editor writes `path` with the mark ` [mod object <mod ID> <modification ID>]` at the end. The mod ID comes from the mod that supplies the scene patch file. The modification ID is the modification's key. Including both IDs lets two mods use the same key without sharing a path. Write each `/` in either ID as `:`.

  Most mod objects sit next to their source in the hierarchy, so their path starts with the source's path. If the source is a part, the mod object sits next to the part's group. Start its path with the group's parent path, then add the part's name and the mark.
- `placement` is required. A mod object without a placement can't be built.
- `markerId` is required when the mod object is a scene marker, such as a Generic track marker or milepost. It gives the mod object its own marker ID as soon as it is built. The mod object never takes its source's registration. The ID follows the replacement ID rules and must differ from the source's marker ID. A later `markerId` can give the mod object another ID, but can't restore the source's ID.

- `teleportName` is optional and applies only to a mod object made from a spawn point (`spawn-point-v1`). If you set it, use a non-empty string without `/`. The game uses it as the mod object's name. To teleport there, enter `/tp` followed by that name. The `target` path remains the object's identity, and the patcher uses the mark to find the object and its descendants. Without `teleportName`, the game uses the last segment of the `target` path as the object's name.
A mod object made from a crossing with pads needs `partMarkerIds`. List one ID per source pad in hierarchy order. Each pad gets its ID when the patcher builds it. Follow the replacement ID rules. Each pad ID must differ from the other pad IDs, from `markerId`, and from every scene marker's ID. Mod objects already require patcher 0.5.0, so this field adds no version requirement.

A mod object made from a crossing mast uses `existing-crossing-mast-v1` for both `source` and `target`. Set the `destinationController` component to `Track.Crossings.GradeCrossingController` and its structure to `crossing-coverage-v1`. Start the mast's target path with the controller's path, then add the mast's name and mark. The mast's fixed placement uses the controller's frame. If the same scene patch file creates the destination controller, list the modification that creates it in `dependsOn`. On reload, Scene Patcher uses the recorded controller.

A mod object made from a crossing with signals is a separate crossing. Its target uses `crossing-coverage-v1`. The patcher copies the source's controller, masts, and crossing pads. The copied controller creates its own bell. The patcher doesn't copy detection spans, whistle signs, or separately duplicated masts from the source.

The mod object's controller starts without a circuit. Trains can trigger the crossing only after its modification adds detection through `relationships.crossingCoverage.additions`. The `circuits` object stays empty because the mod object has no circuit from the map.

The mod object's `placement` is where the patcher builds the crossing. A later change of that placement moves the grade-crossing setup as a whole, as described under [Crossing](#crossing). The game stores the crossing's light, gate, and bell state under a global ID in the save and across multiplayer peers. The mod object gets its own ID from the source's ID and the mod object's mark. The two crossings keep separate states.

Duplicating a crossing without signals creates one mod object with crossbucks and pads. Whistle signs stay with the source. Use `UnityEngine.Transform` as `component` and `crossing-object-v1` as `structure` in both `source` and `target`. The structure distinguishes the crossing from a group with the same component. For a shared path, such as the three crossings under `World/Roads Bryson/Old River Rd`, use the source pad's `padMarkerId`. Assign the copied pads' IDs in `partMarkerIds`. Target a copied crossbuck or pad at its path below the mod object's path. The whole crossing accepts `placement`. Edit the parts for activity and track bindings. See [Crossing without signals](#crossing-without-signals).

When you place a mod object made from a crossing, the game looks for track near each pad. The patcher writes one `segment`, `end`, and `distance` object to `partTrackLocations` for each entry in `partMarkerIds`. If the file omits `partTrackLocations`, give the pads track bindings in separate modifications. To change one of those bindings in the editor, rebind the pad itself. While a pad's segment is gone or too short, the pad has no mesh. The rest of the crossing still loads.

A mod object made from a crossing pad has its own `markerId`. **Place** requires track near the pad. When you place the pad, Scene Patcher writes the track location the game finds to `relationships.trackMarker`. The target uses `crossing-pad-v1`. The mod object sits outside the crossing that contains its source, under the same parent as the crossing. Its path starts with the crossing's parent path, followed by the pad's name and the mark.

A mod object made from a spawn point keeps its source's radius. The patcher builds it when the world loads, so it isn't available before a new game starts and can't be the starting point. Its priority is one below the lowest priority among the map's loaded spawn points, including disabled ones. If a map spawn point has the same name, `/tp` picks the map spawn point first.

A mod object's behavior depends on its source family.

- A mod object made from a part stands beside the part's group as a separate object. It stays in place when the group moves.
- A mod object made from a location sign registers a ground mask where you place it. The mask's effect on the terrain follows the sign.
- A mod object made from a bridge starts fully built and active. Construction and progression don't change its state. A mod object made from a rail bridge doesn't include track because track belongs to the map.
- A mod object made from a Generic track marker or milepost has its own marker ID, so its source keeps its registration. A milepost mod object is never the origin of its prefix, even when its source is.
- A mod object made from a crossing with signals has its own crossing controller. Until the modification adds detection, the controller shows `Trains can't trigger this crossing until you add detection. On the controller's Connections tab, click Add detection.` A crossing pad's surface appears once the pad has a track binding.
- A mod object made from a station map icon appears on the map where you place it. It isn't linked to a station.
- A mod object made from a spawn point uses its `teleportName` as its name in the game. The outliner and the inspector heading show that name.

When you place a mod object made with **Duplicate** from a Generic track marker or milepost, the native map editor writes a generated `markerId` and a `relationships.trackMarker` value. It asks the game for the nearest track within 25 meters of the placement point and binds the mod object there. The editor uses the same radius to move a track-anchored object onto a track. If the game finds no track within that radius, the editor writes `{ "detach": true }` and the mod object has no binding. That isn't a problem. You can set a binding on the **Connections** tab.

On each world load, the patcher builds the mod object from its original if exactly one loaded map object matches `source`. If none matches, it looks in the same scene for a map object with the same component and `build`. It chooses by hierarchy path in ordinal order, then by position among siblings. Neither mod objects nor distance from the placement enter the search.

For a missing spawn point, the patcher uses the first loaded map spawn point in the same order, regardless of its `build`, even if `source` has no `build`. In that case the source lookup fails only if no map spawn point is loaded. For any other missing source, the lookup fails if `source` has no `build` or the patcher can't find a match. When the patcher uses a different source, the Player log warning names the mod object, the scene patch file, the original, and the object the patcher used.

The patcher puts the mod object under the same parent as the object it used. If it used a part, the mod object goes next to that part's group. The patcher creates no parent. It names the mod object from its `target` path and leaves that path as written. It uses the mark ` [mod object <mod ID> <modification ID>]` and the path after it to find the mod object and its descendants. Edits to them still apply wherever the mod object stands. Ordinary targets don't use this fallback.

The patcher builds each mod object at its placement, then applies the modification's other members, such as `active`. Applying the file again doesn't build another mod object. If the file no longer contains a mod object, the patcher removes it even when the world stays loaded.

A mod object uses the edits supported by its source's family, in its own modification. To edit an object below a mod object, such as a part of a copied group, target that object's path below the mod object's path. The native map editor adds the mod object's modification ID to `dependsOn` so the patcher builds the mod object before applying the edit. If you write the scene patch file by hand, include that ID in the edit's `dependsOn` array.

The patcher reports a failed mod object and continues with independent modifications.

| Reason | What to correct |
| --- | --- |
| `The source of this mod object doesn't match any object in the loaded map.` | The patcher couldn't find the original or a loaded object with the same `build`. For a spawn point, this means no map spawn point is loaded. Correct `source` or remove the mod object. |
| `The source of this mod object matches more than one object in the loaded map.` | Add the `markerId` or `mapPosition` key of the source; see [Objects that share a hierarchy path](#objects-that-share-a-hierarchy-path). |
| `Add a placement to the mod object's modification.` | Add `placement`. |
| `Invalid mod object. Use the source's scene, component, and structure in the target. If the source is a part, use scene-object-v1 for the structure. End the target path with [mod object <mod ID> <modification ID>]. Use the ID of the mod that supplies the scene patch file.` | Write `target` as described above. |
| `Invalid mod object: the source's build must be a non-empty string.` | Remove `build`, or duplicate the object again in the native map editor. |
| `Another object already has this mod object's path.` | Remove the other object or choose a new modification ID. If you change the ID, update the mark, descendant paths, and any `dependsOn` lists that refer to the old ID. |
| `Invalid mod object: a mod object that is a scene marker needs a marker ID of its own.` | Add a `markerId` that no other scene marker uses. |
| `Invalid teleport name: only a duplicated spawn point can have a teleport name.` | Remove `teleportName`, or move it to the modification of a mod object made from a spawn point. |
| `Invalid teleport name: a teleport name must be a non-empty string.` | Write the name as a non-empty string, or remove `teleportName`. |
| `Remove any slashes (/) from the teleport name. Slashes separate parts of an object's path.` | Choose a name without `/`. |
| `Replacement ID <ID> is already used by the scene marker <path>. ...` | Choose a `markerId` that differs from the source's and that no scene marker, registration, or map object uses. |
| `Invalid mod object: partMarkerIds must contain a marker ID for each crossing pad of the source. The source has <number> pads, and partMarkerIds has <number> IDs.` | Write one marker ID for each crossing pad of the source, or duplicate the crossing again in the native map editor. |
| `Invalid mod object: partMarkerIds must be a list of marker IDs that differ from each other and from markerId.` | Write `partMarkerIds` as an array of different strings. |
| `Invalid modification: only a mod object can have partMarkerIds.` | Remove `partMarkerIds` from the modification. |

The outliner lists a mod object under the place where it stands because its path doesn't name a map place. The patcher builds the mod object at its placement and makes it active. Game switches, such as progression, don't name it, so they don't affect it. A bridge mod object is complete regardless of its source's construction or progression state.

## Replacement ID

`markerId` gives a supported scene marker a replacement ID. The game registers a track marker's location under its marker ID. When more than one scene marker uses the same ID, they have a duplicate marker ID. A change to one holder removes every holder's registration. With a replacement ID, the target registers under its own ID and stops using the ID shared by the other holders.

Use a string for `markerId`, or omit it to keep the marker ID from the loaded map. A detach, `null`, or another non-string value fails the modification.

Generic track markers, mileposts, starter placement markers, and crossing pads can take a replacement ID. The patcher refuses `markerId` on other targets.

The patcher checks the ID before changing anything.

- Use an ID with no leading or trailing whitespace. An empty ID or an ID made up of whitespace fails. The game reserves the prefixes `passengerStop:` and `flare:` for its own track registrations.
- Choose an ID no other scene marker, map object, or named location registration uses. The patcher names the object using the ID in its refusal. It also refuses new IDs until the game loads the map object manager. If multiple applicable scene patch files declare the same new ID, the patcher refuses all those declarations and logs one warning naming the ID and the mods. The other modifications still apply.
- The same value in two modifications of one scene patch file fails both of them with `is used by more than one modification`. The value names one marker in the file.

The replacement ID applies before the marker's `relationships.trackMarker`, its following placement, and its `active` value, in the same modification. One modification can therefore give the marker an ID and then enable, rebind, or make it follow a track. Without the ID, the duplicate marker ID refuses those settings for every holder. Fixed `placement` is not affected by the duplicate marker ID.

If other holders take replacement IDs in the same file, a modification for the holder that keeps the shared ID needs `dependsOn` when it sets activity, `relationships.trackMarker`, or following placement. It must name the keys of the other holders' replacement-ID modifications so the patcher applies those IDs first. Without these dependencies, the change can run while the ID is still shared and be refused because of the duplicate ID. The editor writes these keys for you. Include them yourself in a hand-written file. While a dependent modification remains, you can't remove a modification it names in `dependsOn` or clear that modification's replacement ID. For example, when `repair-yard-limit` gives the yard limit its replacement ID, the modification of the speed sign that keeps `Mg6m` reads:

```json
"keep-speed-sign-on-track": {
  "target": {
    "scene": "<scene of the speed sign>",
    "path": "<path of the speed sign>",
    "component": "Track.TrackMarker",
    "structure": "track-marker-v1"
  },
  "relationships": {
    "trackMarker": { "segment": "pi3pzp", "end": "a", "distance": 3 }
  },
  "dependsOn": ["repair-yard-limit"]
}
```

If the marker is active and its binding resolves, the patcher registers the location under the replacement ID. The other holders keep their registrations. If the modification fails or you remove it or its `markerId` member, the patcher restores the effective underlying ID and registration using the loaded map and the remaining values.

The member requires patcher 0.5.0 or later; see [dependency minimum](#dependency-minimum). Format version 1 does not change. The engine does not check Lua scripts that look a marker up by ID, such as those that call `NativeTrack.GetMarkerLocation`, or third-party mods that look a marker up by ID. In Railroader 0.6.3, a repaired marker registers under its replacement ID while the other holders keep their registrations, including after Save and a world reload. For the editing steps, see [repair a duplicate marker ID](repairing-duplicate-marker-ids.md).

## Placement

`mode` selects the placement type. The patcher preserves a modification with an unknown mode and skips applying it. See [Current native targets](#current-native-targets) for the `structure` values each target accepts.

Physical placement and logical bindings are separate. A following placement stores its follow anchor inside `placement`. Moving an object leaves its track binding as it was. A track binding changes where a crossing pad sits because that binding places the pad.

A fixed placement uses `mode` `fixed`. Set `position` to three finite JSON numbers and `rotation` to four finite JSON numbers that represent a nonzero quaternion. Use map coordinates unless the part belongs to a group. For a group member, record the part's placement as if the group were at its map placement. For a crossbuck, use its crossing object as the reference. The location sign and bridge adapters require a unit quaternion and convert between the game's map and world coordinates.

If a part can join or leave a group, its fixed placement also accepts `separatePart`. Use `true` to keep the part separate, with position and rotation in map coordinates. Use `false` to make it a group member, with values relative to the group. If you omit the field, Scene Patcher uses the membership from the map's placements. When you place the part, Scene Patcher records the resulting membership. On reload, it uses that result regardless of the scene patch file or load order. Removing the placement restores the map's membership and the part's unedited placement.

A following placement moves the object with its follow anchor, a track location or track node. It accepts the fields below.

| Field | Type | Requirement |
| --- | --- | --- |
| `mode` | string | `following`. |
| `anchor` | object | Required. The follow anchor. Its `type` names what the object follows; the other members depend on the type. |
| `offset` | array | Required. Three finite numbers in meters, in the follow anchor's frame. |
| `rotation` | array | Required. Four finite numbers, a nonzero quaternion applied after the follow anchor's rotation. |
| `lastPlace` | object | Optional. Where the object stands if its track is gone when the world loads. Include exactly `position`, three finite numbers in map coordinates, and `rotation`, four finite numbers that represent a unit quaternion. The editor writes it when you start following, change the offset, or save. |

Format version 1 supports the anchor type `track`. A track anchor has one of two forms.

- Track location. Include exactly `type`, `segment`, `end`, and `distance`. The location follows the rules for a `trackMarker` reference.
- Track node. Include exactly `type` and `node`. Use a non-empty track-node ID.

```json
"placement": {
  "mode": "following",
  "anchor": { "type": "track", "segment": "<segment ID>", "end": "a", "distance": 12.5 },
  "offset": [0, 0, 2],
  "rotation": [0, 0, 0, 1],
  "lastPlace": { "position": [4348.7, 527.3, 5211.1], "rotation": [0, 0, 0, 1] }
}
```

A track node anchor reads `{ "type": "track", "node": "<node ID>" }`.

The patcher checks the placement before changing anything. A faulty follow anchor fails its own modification. The file's independent modifications still apply.

- An `anchor` with a `type` that this patcher version doesn't know, such as one that a later version adds, makes the modification unsupported. `type` is case-sensitive, so `Track` is also unknown. The engine preserves the modification without executing it, and the native map editor keeps it unchanged across Save but refuses to edit it.
- A missing `anchor`, an `anchor` that isn't an object, and a missing `type` or one that isn't a non-empty string are invalid.
- In a track anchor, a malformed `segment`, `end`, `distance`, or `node` is invalid. So is a track anchor that mixes `node` with `segment`, `end`, or `distance`, or holds any member outside its shape.
- As in every placement, an unknown `mode` or an unknown member of `placement` makes the modification unsupported.

When it applies a modification with a track anchor, the engine reads the track's native position and rotation in map coordinates. For a segment location, it reads them from the track graph at `distance` meters from the named end. The frame's forward axis (+z) points along the segment away from that end. For `end` `a`, it points toward end `b`; for `end` `b`, it points toward end `a`. For a track node, the frame uses the node's native position and rotation.

The object's position is the track position plus `offset` rotated by the track rotation. Its rotation is the track rotation followed by `rotation`. Applying the same scene patch file again produces the same placement. Offsets don't accumulate.

If the segment or node is missing or the distance lies outside the segment when the world loads, the patcher places the object at `lastPlace`, and **Problems** lists the object. Without `lastPlace`, the modification fails before moving the object. A track edit alone doesn't change `lastPlace` until the next Save, which stores where the object stands. The patcher uses only the stored anchor. Each application uses the track's current position and rotation with the stored `offset` and `rotation`.

In the native map editor, the patcher applies the edited mod's scene patch file and the files of the mods that own your map's layers. It moves their following objects when their track moves. See [Follow a track or endpoint](following-track.md). In play, the patcher evaluates the track for every applicable scene patch file at world load.

## Relationships

Include at least one of `trackMarker`, `crossingCoverage`, `crossingBell`, or `constructionSegments` in `relationships`.

| Setting | Meaning |
| --- | --- |
| Omitted | The supplying mod leaves the relationship as it is. |
| A reference | Sets or replaces the relationship. |
| `{ "detach": true }` | Clears the relationship. |

You can't detach a rail bridge's construction segments. See [construction segments](#construction-segments). The [crossing bell sound](#crossing-bell-sound) takes a string.

If a modification contains a legacy `relationships.crossingEquipment` entry, it fails with `This modification uses relationships.crossingEquipment, which is no longer supported.` The patcher skips dependent modifications under the usual dependency rules. Independent modifications still apply.

A `trackMarker` reference is an object with exactly these members:

| Field | Type | Requirement |
| --- | --- | --- |
| `segment` | string | Required and non-empty. The ID of a track segment in the loaded track graph. |
| `end` | string | Required. `a` or `b`: the segment end the distance is measured from. |
| `distance` | number | Required. Finite, from 0 to the segment's length, in meters. The patcher treats a value at most 1 mm outside that range as the segment end and leaves the value in the file unchanged. |

A detach object contains only `detach` with the value `true`. `null`, `{}`, `false`, and a detach mixed with reference fields are invalid. Unknown relationship kinds and unknown fields inside `trackMarker` make the modification unsupported; the engine preserves and does not execute it. The target must resolve to an object whose adapter supports the relationship. The patcher refuses a relationship on any other object instead of ignoring it.

The patcher checks the reference before changing anything. If the segment is missing, the ID matches more than one segment, or the distance is outside the segment when the world loads, the object gets the reference from the file but no registration in the track graph, and **Problems** lists it. The modification's other settings still apply. In the editor, the patcher refuses a new reference with such a fault, and the object keeps its relationship and registration.

### Crossing coverage

`crossingCoverage` requires patcher 0.5.0 or later. It is an object that contains `circuits`, `additions`, or both:

| Field | Type | Requirement |
| --- | --- | --- |
| `circuits` | object | Optional. Keyed by circuit ID: the ID of the circuit's island span from the map, which must name a circuit of the target crossing. Contains one entry per explicitly set circuit, and at least one entry. |
| `additions` | object | Optional. Keyed by addition ID. Contains one entry per detection addition, and at least one entry. See Detection additions below. |

An entry under `circuits` contains either the three spans or a detach, and no member that names the circuit:

| Field | Type | Requirement |
| --- | --- | --- |
| `approachA`, `island`, `approachB` | object | Required together, unless the entry detaches. Each contains `from` and `to`, both track locations with the `segment`, `end`, and `distance` fields above. |
| `detach` | boolean | `true`, alone in the entry. The crossing stops evaluating the circuit. |

An omitted circuit keeps its effective coverage. Omitting `crossingCoverage` keeps all circuits as they are. Replacing a circuit makes the controller use owned spans from `from` to `to`. For each approach span, `from` is the end next to the island. Detaching a circuit stops the crossing from evaluating it. The map's own spans stay registered in both cases. Circuits keep their identities and native order.

The modification fails as an invalid definition if `crossingCoverage`, `circuits`, or `additions` is empty or isn't an object, or if a circuit or addition key is empty or only whitespace. The engine preserves the modification and still applies the others. A repeated key inside `circuits` or `additions` is a repeated property name, which rejects the whole scene patch file as described under Scene patch file fields above.

The patcher checks every entry before changing the crossing. The circuit must exist, each segment must resolve once, each distance must lie inside its segment, and every span must have length. The resulting coverage must still include at least one detecting circuit. If a check fails, coverage stays as it was. Circuits in the file whose track is gone when the world loads are the exception. They stay in place without detecting trains, **Problems** lists them, and the modification's other settings still apply, even if no other circuit detects trains. A span doesn't detect trains while the segment at either of its ends is missing.

Unknown fields in `crossingCoverage` or an entry make the modification unsupported. An entry with `detach` and span fields, `"detach": false`, an entry that is not an object, and a partial set of spans are invalid.

#### Detection additions

A detection addition makes the target crossing detect explicitly selected extra tracks. The patcher builds and owns its circuit alongside the crossing's native circuits. An entry under `additions` is keyed by the addition's ID, which is unique in the scene patch file and scoped to the supplying mod. The entry contains exactly these members:

| Field | Type | Requirement |
| --- | --- | --- |
| `approachA`, `island`, `approachB` | object | All required. Each contains `from` and `to`, both track locations with the `segment`, `end`, and `distance` fields above. |

The supplying mod's identifier and the addition ID identify the addition across loads. Two mods can use the same ID for separate additions. Within one file, use an addition ID in only one modification. If two modifications use it, both fail regardless of their order.

The three spans define the track and distance that get detection. The patcher uses the locations in the entry. An addition accepts no `detach` member. Remove the entry to remove the addition.

Before changing anything, the engine checks an addition's selected tracks. Each segment must exist exactly once, each distance must lie inside its segment, and no span may have zero length. An addition counts toward the requirement that a crossing keep at least one detecting circuit. The engine refuses a scene patch file result that leaves no detecting circuit or addition. An addition in the file whose track is gone when the world loads is an exception. It stays without detecting trains, **Problems** lists it, and the modification's other settings still apply, even if nothing else detects trains.

For each addition, the patcher builds a circuit with three owned spans, registers the spans in the track graph, and puts the circuit after the native circuits. The scoped identity determines added circuit order. Within a mod, the patcher sorts by addition ID in ordinal order. When applying the file again, it keeps the circuit and any span whose track is unchanged. For changed roles, it replaces the spans. Removing an addition removes the circuit and unregisters and destroys its spans. Native circuits and other additions keep their state.

### Crossing bell sound

Use `relationships.crossingBell` to choose the sound for the target grade crossing. It requires patcher 0.5.0 or later. The value must be a string. Use `none` to silence the crossing, `default` to use the game's crossing bell, or a Bell definition identifier to use that sound from the edited mod or a loaded dependency. The following example selects a Bell definition.

```json
"relationships": {
  "crossingBell": "rr/bell-uss-teardrop-crossing-rh"
}
```

The target is the crossing controller. On the controller's **Connections** tab, **Bell sound** offers **None**, **Default**, and the available Bell definitions. If the selected definition is missing at runtime, the modification fails and reports the identifier. See [choose a crossing bell sound](correcting-crossing-coverage.md#choose-the-crossing-bell-sound).
[Snapping to track](snapping-to-track.md) stores a fixed placement. The editor uses a point on the selected segment's curve or the selected node's position. Rotation, activity, and logical bindings stay as they are. The file stores only the resulting placement, which stays fixed if the track moves. Snapping adds no dependency minimum.

## Starter placement

`starterPlacement` controls where a cut of starting cars appears in a new company game and whether it starts as a wreck. It sets the starter placement marker's track location, the car placement's wreck setting, or both. The track location is where the front of the cut starts. Identify the marker with target `component` `Track.TrackMarker` and `structure` `starter-placement-v1`.

The object accepts only the fields below. It must contain `track`, `wreck`, or both.

| Field | Type | Requirement |
| --- | --- | --- |
| `setup` | string | Required and non-empty. The identifier of the setup whose car placement reads the marker. |
| `track` | object | Optional. The marker's track location. Must contain exactly `segment`, `end`, and `distance`, following the rules for a `trackMarker` reference. The parser accepts `{ "detach": true }`, but the engine refuses to apply it. |
| `wreck` | boolean | Optional. `true` starts the cars derailed, using the game's own wreck behavior. `false` starts them on the track. All other values, including `null`, are invalid. |

The cut extends from the track location toward the segment end from which `distance` is measured. With `end` set to `a`, it extends toward end `a`; with `end` set to `b`, it extends toward end `b`.

Omit `track` to leave the marker's track location alone. Omit `wreck` to keep the car placement's native wreck setting. The patcher reapplies an explicit `wreck` value even when it matches the native value. Omit `starterPlacement` to leave both settings alone.

A starter placement marker also accepts `markerId`, `placement`, and `active`, alone or with `starterPlacement`. The game reads the marker's track location to place the cars. Its position and activity do not affect that placement. Set the track location through `starterPlacement`, which is the only supported way to change the binding.

Before changing anything, the engine refuses these invalid definitions:

- A track location whose segment is missing or ambiguous. The refusal names the segment.
- A distance outside the segment. The refusal gives the distance and the segment's length.
- A detach, a `setup` other than the setup whose car placement reads the marker, or a marker read by no car placement of an active setup or by more than one. The refusal gives the reason. This also applies to a modification that sets only `wreck`.
- A location where the whole car cut, together with the cuts of the setup's other placements, fails the game's placement rule. The refusal names the car placement, its cars and length, and the game's reason.

For each other car cut, the patcher uses the track location set in the scene patch file, or the cut's current location if the file leaves it alone. The result is independent of modification order. A refused modification leaves the marker and wreck setting as they were. Independent modifications still apply. See [what the patcher checks](placing-starter-markers.md#what-the-patcher-checks-first).

If an application fails after changes have begun, the engine restores the captured wreck setting, track location, and registration. Removing the modification or its `wreck` member restores the wreck setting the car placement has without this mod, recalculated from the loaded map and remaining values.

## Objects the game switches

Besides track-group activation, the game uses these controllers to switch some listed objects on and off in Railroader 0.6.3:

- A progression controller (`Game.Progression.ProgressionEntityObjectController`) on a place's scene object below `World/Large Scenery`. It sets the objects of its lists from the progression state of its industry or passenger stop, when it starts and whenever the industries change. It switches 13 station map icons, the station groups `Cochran flagstopstation`, `Alarka Depot`, and `Alarka Jct Station`, and the track marker on `Hemingway flagstopstation`.
- A map feature (`Game.Progression.MapFeature`). It sets the objects of its `gameObjectsEnableOnUnlock` list from whether it is unlocked. The `signals` map feature switches the track markers `Sign Begin CTC Andrews` and `Sign Begin CTC Sylva`.
- A rail bridge's construction controller, described under [Group](#scene-object).

These rules apply only to objects named directly in a list. Switching an object that contains another object doesn't count as switching the object inside it. For every directly named object, regardless of family:

- `"active": false` is an explicit disable that keeps the object inactive through the switch. The patcher points each list entry that names the object at a hidden stand-in object, so the game's later switches set the stand-in, and the object stays inactive.
- An omitted `active` leaves the switching to the game, as without the patcher.
- `"active": true`, clearing `active`, and removing the modification return the object to the state that the switch gives it now, and the switch sets the object again from then on. The patcher verifies the `active` value, not the activity the switch chose, so an enabled object that progression keeps off still verifies.
- Undo and Redo of the disable keep the object consistent with the switch's current state.

For a track marker whose activity also follows a track group, `active: false` keeps the marker inactive even when its track group or the map feature or progression controller would switch it on. The patcher still refuses `active: true`, as described in [Markers with group-driven activity](#markers-with-group-driven-activity).

For an explicit disable, the **Object** tab and the footer warn in amber when progression or a map feature would otherwise turn the object on. Click **Enable** or **Clear activity** to return control to the game. If activity follows a track group, use **Clear activity**, the only available option. **Dependencies** still lists the switches that control the object. If the game has switched an object off and it has no explicit disable, **Enabled** shows `Yes, but currently switched off by the game`.

The patcher refuses to disable an object if it couldn't keep it disabled. This applies to station groups and parts, station map icons, track markers including mileposts and crossing pads, and existing crossing masts and bells. The patcher gives the reason before changing anything, whether the disable comes from the native map editor, a hand-written scene patch file, or an import. The modification fails, but the file's other modifications still apply and you can still enable the object.

**Disable** is unavailable in two cases.

- Progression or a map feature switches the object, but the patcher cannot share its activity in this load. The reason is `Scene Patcher can't keep this object disabled because progression or a map feature can still switch it on.`
- A progression controller or map feature names the object, but the game's members for that switch are unavailable in the build. The reason is `Scene Patcher can't keep this object disabled on this game build. Progression could still switch it on.`, or `Scene Patcher can't keep this object disabled on this game build. The map feature could still switch it on.` The Player log also names the missing members.

The native map editor gives the same reason on **Disable**. These refusals still need live verification.

## Several mods

In play, the patcher looks for `Data/scene-patches.json` in each loaded mod. The supplying mod must list `crankyant/scene-patcher` under `dependencies.required` in `Info.json`. If the dependency is missing, the patcher skips that file and writes one Player log warning. It processes the other files in Railroader's mod load order. This order comes from the game's loaded mod list. Map layers and file content do not set priorities.

The patcher skips a file whose `sourceMap.mapId` matches neither the selected map definition nor one of its resolved map layers. The warning names the supplying mod, its identifier and version, `Data/scene-patches.json`, and the two map contexts. No report is needed for a file meant for another map. When you click **Editor** on the main menu, the game first loads `rr/editor-default-map` and the patcher suppresses this warning for that load.

With **Debug logging** on, the Player log has one debug line per scene patch file for each load attempt, such as `... map rr/bushnell-whittier (layers none): My mod [me/my-mod] scene patch file for rr/bushnell-whittier: 2 of 2 modifications applied, 0 failed, 0 unchanged`, or `... scene patch file for me/my-map skipped: not the loaded map or one of its layers`. A skipped scene patch file keeps its one **Log** window row, which is its only Player log line while **Debug logging** is off. In the native map editor, the patcher applies the edited mod's file and the files of the mods that own your map's layers.

A failed scene patch file or modification leaves earlier changes in place and lets later files apply. If the patcher can't read a scene patch file or its `Info.json`, it skips that mod's scene changes.

When scene patch files from different mods set different values for the same setting of an existing target, the runtime adds one informational game message for that object during play. It names the object as `scene/path [component]` and gives each setting, the mods that set it, and the mod whose value the patcher uses. The settings are `active`, the whole `placement`, the track binding, `padLength`, the bell sound, the construction segments, the starter track location, **Start derailed**, and each detection circuit.

Scene patch files apply in load order, so the patcher uses the value of the mod that loads last. Equal values and modifications that aren't applied give no notice. A mod that requires the other mod, directly or through other enabled mods, gives none either. The native map editor shows no overlap notices.

## Runtime failure reports

The runtime reports failed scene patch files and modifications in the game's **Log** or the Player log. A modification warning identifies Railroader Scene Patcher as its source. It includes the supplying mod's name, ID, and version, `Data/scene-patches.json`, the operation, any resolved target, the error, and the patcher and game versions.

For an invalid definition, the warning directs you to the supplying mod author. It includes the author's name and the mod's HTTP or HTTPS website when available. For a patcher fault or unknown cause, it ends with `Report this to the Scene Patcher author.`

The patcher directs invalid definitions to the mod author and directs unknown errors or patcher faults to the Scene Patcher author. It reports a given source and operation once per loaded world.

## Current native targets

### Location sign

A location sign target uses `Helpers.Culling.RendererCuller` as `component` and `location-sign-v1` as `structure`, if present. The sign needs that culler and exactly one `Map.Runtime.MaskComponents.CircleMapMask`. Both must be enabled and their parents active. A flattening mask moves with the sign, and the game rebuilds the terrain at both positions. The patcher refuses a hierarchy with a `Track.*` component, another culler, another mask, another culling handler, or a missing script. A location sign can use `active` and has no track binding. Its capability requires the game's map conversion, culling, mask, terrain tile, and terrain completion functions.

After setting the location sign's placement, the patcher requests a culling-position update and rebuilds the circle map mask. It then checks that the culling sphere and every mask registration are at the location sign's position. For a disabled location sign, neither registration may remain. A mismatch fails the modification and restores the captured placement, activity, and registrations.

The game regenerates terrain output at the old and new positions. The patcher marks a position complete when the game reports a rebuilt tile that covers it and has no terrain work pending. An unbuilt tile needs no rebuild. After 30 seconds, the patcher reports which positions finished and which are still pending. The modification stays applied. Save stores the placement. The game regenerates terrain output from it, leaving native edited terrain tiles alone.

If a change fails and restoration is verified, later modifications of the same location sign fail until the restored terrain output completes. If that output stops, or restoration cannot be verified, they fail for the rest of the load.

An isolated native test on Railroader 0.6.2 build 26335745 observed the rendered Sylva location sign, updated culling sphere, and registered mask at the desired placement, with settled terrain output. The sampled tree regions were empty. A separate research trial on the same build moved the Sylva location sign's mask onto one generated tree. The tree disappeared from the generated tile output and returned after restoration. Other location signs qualify through the component pattern without individual trials.

### Bridge

The Ela bridge root is at `World/Large Scenery/Ela/Ela Bridge`. Use `Helpers.Culling.RendererCuller` as `component`, `bridge-colliders-v1` as `structure`, and the `scene` from the inspected identity. The editor writes the structure on Save. The modification can set `placement`, `active`, or both.

The patcher moves the bridge root and enables or disables it. Its colliders and renderer cullers move with it. The patcher refreshes the culling position of every active culler in the hierarchy and synchronizes the physics scene.

The parents of the root and its root culler must be active. The hierarchy must contain at least one collider, no rigidbody, and no track-owned component. No construction-scenery entry may switch the root. Before anything changes, the collider identities, shapes, enabled flags, and positions relative to the root must match their first observation in the load.

After a change, the patcher checks the root's placement and activity, the collider layout, and collider activity under the root. It also checks that the construction-scenery controller that references the bridge and any loaded generated trestles within 250 m of the bridge stay unchanged. Separate track-owned scenery never moves with the hierarchy. If a check fails, the modification fails and the patcher restores the captured bridge state. Incomplete cleanup blocks further operations on the bridge for the load. See [move or disable a bridge with its collision](placing-bridges.md) for editing instructions and limits.

### Station map icon

A station map icon has a `UI.Map.MapIcon` component and sits directly under `World/Map Labels/Station Icons`. Use `UI.Map.MapIcon` as `component` and `station-map-icon-v1` as `structure`, if present. The native map editor writes the structure on Save.

An icon elsewhere, or deeper below `World/Map Labels/Station Icons`, doesn't resolve. Neither does an icon that the game creates for a car or player while it runs. The inventory gives each icon its own row and gives the `Station Icons` object no row of its own. A modification may set `placement`, `active`, or both.

The patcher moves the icon's object and enables or disables it. The map draws the icon where its object stands. In Railroader 0.6.3, a moved Bryson icon appeared 300 m east of its original position in play. By the game's code, an icon registers with the map when it is enabled and leaves it when it is disabled, through its own lifecycle (`UI.Map.MapIcon.OnEnable`, `OnDisable`; `UI.Map.MapBuilder.Add`, `Remove`). The station's track span, depot house and station agent are native map data in `Map.json`; no modification of an icon changes them. Before changing anything, the patcher checks that the icon's scene is loaded, its hierarchy contains no missing script, rigidbody, or culler, and its map coordinates are readable. A culler causes the patcher to refuse only the icon whose hierarchy contains it.

After a change, the patcher checks the icon's placement and activity and verifies that the icon is still in the same object. Once the map exists, the patcher checks that the map has the icon registered while the icon and its parents are active. If a check fails, the modification fails and the patcher restores the captured placement and activity. Incomplete cleanup blocks further operations on the icon for the load.

At load and when industries change, the game's progression switches 13 icons on or off with their stations. `"active": false` keeps an icon inactive through that switch, as described in [objects the game switches](#objects-the-game-switches). See [move or disable a station map icon](moving-station-map-icons.md) for editing instructions and limits.

<a id="scene-object"></a>

### Group

The patcher recognizes objects in the Group family. The target `scene` and `path` name the group, its `component` is `UnityEngine.Transform`, and `structure`, when present, must be `scene-object-v1`. The native map editor's Save writes the structure.

A group is a scene object one level below an object that contains only other groups under `World`. Under `World/Large Scenery`, it is one level below a place's object. `World/Large Scenery/Almond Bridge` is itself a group. It contains one rail bridge construction, with `Abutments` and `Steel` as parts. When an object contains only other groups and those include crossings, or crossings and road bridges, the inventory lists its children by their family or group.

To appear in this family, a group must meet all these conditions:

- The scene serializes it.
- It isn't a `Map.json` object and no other family lists it.
- At or below it, an object saved by the scene has a renderer, collider, light, storage pile (`Scenery.Pile`) or log pond (`Scenery.LogPond`).

A candidate without one of those components isn't listed at all. A collider built by the game while the camera is near doesn't count. For a storage pile, the pile itself counts, but its generated collider doesn't.

`World/Large Scenery/Robinson Gap Mine/Coal Loader`, which has a car loader (`RollingStock.CarContentSwapper`), is a decorative group under Industry props. Target the group with `scene-object-v1` and its parts with `child-object-v1`. The game loads Robinson Gap coal by teleport between the industry's native track spans, not at the loader, so neither `placement` nor `active` changes where loading happens.

The patcher lists groups that contain a station click spot, spawn point, map icon, or certain other native components for inspection only. It also excludes groups that contain a construction controller (`Game.Mow.TrackConstructionScenery`) outside a supported rail bridge from whole-group edits. Edit individual spawn points through the [Spawn point](#spawn-point) family.

An eligible group that contains track markers can move as a whole. Markers with following placement stay relative to their anchors. The other markers move with the group. Each marker keeps its track binding. The group can't use `active`. See [Groups with track markers](moving-scene-objects.md#groups-with-track-markers).

Rail bridges outside Ela belong to this family. They appear under Bridge / Rail bridges as `World/Large Scenery/Bryson/Bridge 1`, `World/Large Scenery/Almond Bridge`, and `World/Large Scenery/Plate Girder Bridge`. The parts of the Plate Girder Bridge are its five panels, its two end sections, and the six models in each end section. A modification moves only the bridge. The track it carries is native map data and keeps its own trestle or steel flags.

Progression controllers switch the station groups `Cochran flagstopstation`, `Alarka Depot`, and `Alarka Jct Station`. `"active": false` keeps a group inactive through that switch, as described in [objects the game switches](#objects-the-game-switches).

Bryson Bridge 1 and the Almond Bridge are rail bridge constructions. Each has a construction controller (`Game.Mow.TrackConstructionScenery`) that lists its construction segments by ID. The controller switches the bridge's parts on or off based on the construction state of those track segments. `"active": false` keeps a group or part off even when the controller would switch it on. If you omit `"active": false` or set `"active": true`, the controller switches the object.

A rail bridge or any of its parts can use fixed or [following placement](#placement). The follow anchor and the construction segments are separate references. The patcher reads construction segment IDs without resolving them, so a segment missing from the track graph doesn't cause a patcher failure. In Railroader 0.6.3, the parts of Bryson Bridge 1 stayed visible after a construction segment was removed, and the game reported an error on world load. See [Construction segments](#construction-segments).

Road bridges are groups of this family under Bridge / Road bridges. This includes every group whose name contains `Road Bridge` below `World/Large Scenery` or below the `World/Roads` objects that contain only other groups. `World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m` is one example. It shares its parent object with a grade-crossing setup. The road they carry is native map data; a modification moves only the bridge. A road bridge's `placement` can be fixed or `following`, as for other groups. Each road bridge has a renderer culler and a scene ground mask on the bridge itself. See [scene ground masks](#scene-ground-masks).

Each crossbuck of an unprotected crossing is a group of this family under Grade crossing, wherever its crossing stands below `World`. The crossbuck itself is the group, such as `World/Roads Andrews/Crossing Unprotected - Robbinsville/Sign-Crossing0 (1)`. Its model and LOD levels aren't parts. A crossbuck's `placement` can be fixed or `following`, as for other groups, and it accepts `active`. The crossing pad and whistle signs beside it keep their own families and do not move with it.

Where unprotected crossings share one path, as the three crossings below `World/Roads Bryson/Old River Rd` do, their crossbucks also share a hierarchy path, such as `World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)`. Identify a crossbuck by that path and the target member `padMarkerId`, the marker ID of its crossing's pad (`Mbkd`, `M0sh`, or `Mgdu` there). Without `padMarkerId`, the shared path names every crossbuck at it, and the modification fails as ambiguous. A `padMarkerId` that matches no pad at that path identifies no crossbuck and also fails.

If the path uniquely identifies the crossbuck, the patcher refuses `padMarkerId` with `This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. Remove padMarkerId from this target.` Other targets in the Group family also refuse `padMarkerId`. A refusal changes nothing, and the other modifications still apply.

```json
"target": {
  "scene": "<scene from the inspected identity>",
  "path": "World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)",
  "component": "UnityEngine.Transform",
  "structure": "scene-object-v1",
  "padMarkerId": "Mbkd"
}
```

A path that names no listed group, or more than one, fails the modification before changing anything. A modification may set `placement`, `active`, or both, and for Bryson Bridge 1 and the Almond Bridge also `relationships.constructionSegments`; see [construction segments](#construction-segments).

The patcher refuses `placement` before changing anything if a renderer of the group, or of an object below it, belongs to a static batch. Railroader draws such a renderer from a combined scene mesh, so it would stay at its old position. The patcher can apply `active` on its own.

The patcher sets the group's physical placement and activity. Members that support whole-group placement move with the group. Each part keeps its own activity setting. The patcher converts placement from map coordinates through the current origin, as it does for other objects below `World`.

After a move, the patcher refreshes enabled renderer and game-object cullers, moves each simple culler's sphere, and synchronizes physics. Disabling a group without separate parts stops its culling. If the group has separate parts, the patcher disables the members' outputs and keeps culling the separate parts. The hierarchy must have no missing scripts or rigidbodies.

After a change, the patcher checks the group's placement and activity. It checks each part's placement relative to the group, including parts with their own placement. It also checks each part's own activity unless a culler switches it. For a group or part that a construction controller switches, the check covers its `active` value and ignores the activity the controller chose. Every enabled culler's sphere must be at its culler.

For a rail or road bridge, each collider must keep its shape and enabled state. The physics bounds of each box, sphere, or capsule collider must follow its transform. For a rail bridge, the generated trestles within 250 m of the bridge must also stay unchanged. The patcher refuses a rail bridge with a `Track.*` or `AutoTrestle.*` component. If a check fails after a change, the modification fails and the patcher restores the captured group state. Incomplete cleanup blocks further operations on the group for the load. See [move or disable a group and its parts](moving-scene-objects.md) for editing instructions and limits.

<a id="child-object"></a>

### Part

A part belongs to a group. Use `UnityEngine.Transform` as `component` and `child-object-v1` as `structure`, if present. The native map editor writes the structure on Save.

A part is a scene object below a listed group, at any depth. The scene must serialize it. The part needs a renderer, collider, light, storage pile, or log pond at or below it, or a [ground mask](#scene-ground-masks). The patcher excludes the following objects.

- Objects below a group listed as inspection only.
- Siblings with the same name under the same parent, and objects below them.
- An object with a `KeyValueBoolAnimator`, and everything below it, because the game animates it.
- An object that only carries a simple culler. It sits below a group and contains other objects. It has a simple culler (`Helpers.SimpleCuller`) and no renderer, collider, light, storage pile, or log pond of its own. The objects below it are parts, and their paths include it. A modification targeting it fails before any change and gives that reason.
- A LOD group level, which belongs to the object with the LOD group.
- An object listed by another family.

A path that names no part or more than one fails before changing anything. A modification may set `placement`, `active`, or both. As for a group, the patcher refuses `placement` if a renderer of the part, or of an object below it, belongs to a static batch. The patcher refuses `active` before changing anything for a part that a game-object culler switches by camera distance. The culler would override a stored setting, so the patcher cannot maintain it and never changes that part's activity. `"active": false` keeps a part off even when its rail bridge's construction controller would switch it on.

The file records fixed placement relative to the group. Its values match the part's map coordinates with the group at its map placement. Inside a mod object, placement is relative to that mod object at the origin with no rotation. Objects below the part move with it. The group and other parts keep their placement and activity.

A part with its own fixed placement moves with its group or with a part above it. If that object moves later, the part keeps its placement relative to it, regardless of scene patch file, key order, or load order. The patcher applies the group's placement first, then the parts' placements. A part with a following placement takes its position and rotation from its track anchor and stored offset and rotation. When its group or crossing setup moves, the part stays on its track, and the rest of the group moves around it.

A part without a placement modification keeps its place relative to the object directly above it, whether the group or another part. Removing a part's modification in **Scene Patcher** returns it to its unmodified placement relative to that object at the object's current position.

After a change, the patcher checks the part's placement and activity. It checks that the group and the other parts kept their placement and activity, and that everything below the part kept its placement relative to the part. The patcher refreshes every enabled culling sphere in the group. Each culler keeps the radius from the scene.

A part that moves outside an ancestor culler's sphere gets its own sphere around its renderer, collider, and light bounds. The patcher registers the sphere with the game's culling manager. It removes the sphere when the part moves back inside, when you disable the part, or when you remove its modification. The file stores no sphere data.

If a check fails, the modification fails and the patcher restores the captured part state. Incomplete cleanup blocks further operations on the part for the load.

#### Storage piles and industry props

The storage displays `Andrews Snowbird Paper`, `Sylva Paperboard`, and `Connelly` below `World/Large Scenery` are groups, and each storage pile in them is a part, such as `World/Large Scenery/Whittier/Connelly/Log Pile L1a` or `World/Large Scenery/Andrews/Andrews Snowbird Paper/Pulpwood Piles/Pile (3)`. Target each group with `scene-object-v1` and each part with `child-object-v1`. A pile shows the storage of its industry through a `Scenery.BulkIndustryStorageSynchronizer`, which names the industry component and the load by ID. Neither `placement` nor `active` changes that storage.

After a change, every enabled pile in the group that has moved updates its culling sphere to its new position. If the pile is showing logs, it lays them out again there. A pile culled by the camera lays them out when it becomes visible again. If a sphere isn't at the pile's new position with the pile's radius, the modification fails and restores the group or part. The game builds a pile's collider child while the camera is near. The scene doesn't save that child, and it isn't a part, but it moves with the pile. If the game members needed to refresh piles are unavailable, the patcher refuses edits to any group that contains a pile and to its parts before making any change.

Industry positions, native track spans, and their delivery and loading points are native map data in `Map.json`. No modification targets them, and moving a decorative industry prop or a storage display leaves them in place, so loading and unloading on the native track spans are unchanged.

#### Lake surfaces

A lake surface is a `LakePolygon` with its water mesh, saved in the scene. The groups `World/Large Scenery/Whittier/Whittier Log Pond`, `World/Rivers/Fontana Lake (1)`, and `World/Rivers/Fontana Lake (2)` each contain one. Target each group with `scene-object-v1` and each part with `child-object-v1`. `Whittier Log Pond` has two parts. `Whittier Saw Mill Log Pond` is the water mesh, and `LogPond` is a `Scenery.LogPond` that lays out the logs of the sawmill's storage. A Fontana lake has no parts and has a renderer culler on the lake itself.

The patcher sets the placement of the object that carries the water mesh, or of the group above it. The lake masks and rivers in `Map.json` are native map data. They shape and color the terrain. No modification targets them, and moving a lake surface leaves them in place.

The patcher refuses `placement` if a lake surface's renderer belongs to a static batch. Railroader would still draw the water at its old position. The patcher can apply `active` on its own.

The log pond shows its storage through a `Scenery.BulkIndustryStorageSynchronizer`, as a storage pile does, and neither `placement` nor `active` changes that storage. After a change, the patcher moves the log pond's culling sphere and has it lay out its logs again where it stands, under the same checks as a pile; a log pond builds no collider.

#### Scene ground masks

A scene ground mask is a `Map.Runtime.MaskComponents` component that the scene saves. It registers a shape in the game's terrain system where its object stands. Each station and depot group has a `RectangleMapMask` on a part named `Mask`. The inventory names that part on the group and any part above it. Target the groups with `scene-object-v1` and their parts with `child-object-v1`. The inventory lists an object with a mask as a part even without a renderer, collider, or light.

When a group or part moves, the patcher checks each affected enabled mask. If a mask moved, the patcher rebuilds it with the center and rotation of the object that holds it. The game regenerates terrain and vegetation at both positions. The patcher tracks the output at the mask's center. Save leaves terrain generation to the game. If a part with its own placement moves with its group, its mask moves with it.

The patcher expects `"active": false` to release a mask and `"active": true` to register it again. If the mask doesn't agree with the activity, the edit fails. This hasn't yet been observed in Railroader.

A mask that also flattens the ground moves in the same way. The patcher rebuilds the mask at the object with the mask. The game then rebuilds each affected terrain tile from its base heights and the masks registered on it. At the old position, it restores the ground height without the mask. At the new position, the mask flattens the ground. In Railroader 0.6.3, all station and depot masks flatten the ground.

For a bridge (`bridge-colliders-v1`), milepost (`milepost-v1`), station map icon (`station-map-icon-v1`), or spawn point (`spawn-point-v1`), the patcher moves enabled scene ground masks on the object and its children in the same way. That includes masks that flatten the ground. The patcher tracks the edited object's terrain output. On the Railroader 0.6.3 base-game map, none of these objects has a mask.

A road bridge can have its mask on the bridge itself. The Railroader 0.6.3 scene uses a `RectangleMapMask` as long as the bridge and configures it to cut trees. A placement of the group rebuilds the mask at the bridge and tracks the terrain output for the group; a placement of a part leaves the mask where it is. The mask of `World/Roads Dillsboro/Old Home Town Road Bridge` also flattens the ground and moves with the group in the same way. The mask component of `World/Roads Whittier/Whittier Road Bridge` is disabled in the scene and has no registration. Changing the group's placement or `active` value rebuilds nothing and starts no terrain output. The inventory names no ground mask for the group. In Railroader 0.6.3, a move of Whittier Road Bridge showed no mask dependency and started no terrain output.

The Generic track marker on the root of Hemingway flagstopstation keeps its own `track-marker-v1` target. The station isn't in the Group family. A placement of the marker moves the ground mask below it, which also flattens the ground. The patcher handles this move and any `active` change in the same way as for a group. Every other `track-marker-v1` target does the same with the masks on the object and its children. This includes a mask on a location sign, such as a `Loc:` sign, that moves with its parent. A `location-sign-v1` target moves its own mask with the location sign.

In Railroader 0.6.3, the US19 Gov Island road bridge's tree-cutting mask moved with the bridge. A test build that moved Wilmot Station with its mask showed flat ground at the new position and vegetation back at the old position, judged by eye. Ground heights after Undo and removal have not been compared numerically in play. The automated tests use a controlled mask and terrain system to check that masks are rebuilt, including those that flatten the ground. They also check the terrain output, masks under the other families above, the Hemingway track marker, restoration, Undo, Redo, Save, and reload. A mask whose shape crosses a terrain tile border is tracked on the tile of its center only, and **Retry** asks again only for that tile; location signs behave the same way. A road bridge mask is as long as its bridge, up to 200 m for `Almond Road Bridge` and 60 m for the bridge at US19 Gov Island, so the tracked output can complete while a neighboring tile is still being rebuilt. Without the game's ground mask members, the patcher refuses groups with a mask and all their parts. The Hemingway marker is not refused and would move without its mask.

#### Buildings with pickable toggles

The groups `World/Large Scenery/Bryson/Bryson Section House`, `World/Large Scenery/Bryson/Bryson Tower Chance Clayton`, `World/Large Scenery/Bryson/Bryson Turntable`, and `World/Large Scenery/Dillsboro Turntable/Roundhouse 3` are listed under Trackside props. They have pickable toggles (`RollingStock.Controls.KeyValuePickableToggle`). Target the groups with `scene-object-v1` and their parts with `child-object-v1`.

- A lantern's toggle stands on its `TrainmanLantern` part, with the `Effects.LanternController` that switches the lantern: `.../Bryson Section House/TrainmanLantern` and `.../Bryson Tower Chance Clayton/Culling Container/TrainmanLantern`. Every frame, the game turns the lantern's flame toward the camera and scales it. The flame is the object named by the controller's `filamentRenderer`. It and every object below it aren't parts, but move with the lantern.
- A stall's toggle stands on `Roundhouse Modular A Stall` below each stall, with the `KeyValueBoolAnimator` that opens its doors. That object and everything below it are not parts; the stall above it is, such as `.../Bryson Turntable/Roundhouse/Stall (2)` or `.../Roundhouse 3/Stall (1)`. A modification that names the animated object or a door fails before any change.
- The tower's name text is the part `.../Bryson Tower Chance Clayton/Culling Container/Sign-Station/Text`, a `TMPro.TextMeshPro` whose text the scene saves. `Culling Container` only carries a simple culler, so it is not a part.

In the game code, a toggle is picked through a collider at or below its object and flips one Boolean key of the nearest key-value object (`KeyValue.Runtime.KeyValueObject`) above it; it reads no position. That key-value object carries a `RollingStock.Controls.GlobalKeyValueObject` with a `globalObjectId`; the game save keeps the key values by that ID, not by position. It stands on the `Bryson Section House` and `Roundhouse 3` groups themselves, on the `Roundhouse` part of `Bryson Turntable`, and on the tower's `Culling Container`. In Railroader 0.6.3, the moved Bryson Section House lantern and Bryson roundhouse doors worked at their new positions. Their states survived Save & Quit and reload. `placement` and `active` never write a key, an ID, or a stored value. With `active` set to `false` on a toggle's object or above it, the toggle cannot be clicked. With `active` set to `false` on the key-value object's object or above it, the game unregisters its ID, so a game save made while it is disabled might not keep the stored values. The patcher does not refuse such a modification. The turntable and the tracks into the stalls are native map data in `Map.json`; no modification targets them.

### Spawn point

A spawn point has a `Character.SpawnPoint` component. Examples appear under `World/POIs`. Use `Character.SpawnPoint` as `component`, `spawn-point-v1` as `structure`, and the `scene` from the inspected identity. The editor writes the structure on Save. The target must resolve to one loaded spawn point. The modification can set `placement`, `active`, or both.

The patcher moves the spawn point's transform and sets its activity. A spawn point has no renderer, collider, or culler. In Railroader 0.6.3, a new East Whittier company game started at its moved spawn point when the map had no native spawns. The `/tp` command used the moved Alarka point. Rescue and the precedence between native spawns and a company start setup remain unverified.

The patcher applies eligible spawn point modifications before the new game reads the start point. Modifications with `dependsOn` entries or a following placement wait for the normal world load. After a change, the patcher verifies placement and activity. If verification fails, it restores the captured state.

Native spawns in the `spawns` section of `Map.json` are native map data. The native map editor edits them in its **Spawns** category, and the patcher does not list or change them. See [move player spawn points](moving-spawn-points.md) for editing instructions.

### Existing crossing mast and bell

The patcher recognizes the masts and bell of an existing crossing. A mast's target `scene` and `path` identify its light object, such as `.../Grade Crossing - Bryson Everett/Signal 1/Signal 1`. Its `component` is `Track.KeyValueLampMaterialController`. If `structure` is present, it must be `existing-crossing-mast-v1`. The gate on a child of the light object is part of the mast and cannot be targeted separately.

A bell's target identifies the bell player that the crossing controller creates at `.../Crossing Bell`. Its `component` is `Audio.IntegerLoopingPlayer`. If `structure` is present, it must be `existing-crossing-bell-v1`. The native map editor's Save writes the structure for both masts and bells.

A mast matches `existing-crossing-mast-v1` when it meets these requirements:

- Its light object is below a crossing controller, and that controller's key-value object is the nearest key-value object above it.
- Each lamp and gate on or below the light object observes the `lights` or `gates` key published by the controller.
- Every lamp target is inside the mast's hierarchy.
- No gate is elsewhere under the light object's parent.
- The mast contains no second light object, crossing controller, key-value object, detection span, game-object culler, bell player, rigidbody, or missing script.
- No track-relative component switches the mast with a track group.
- No other loaded object shares its hierarchy path.
- The patcher did not add the equipment.

A bell matches `existing-crossing-bell-v1` when it is the bell player created by its crossing controller and the controller is enabled. If a target matches no object, matches more than one object, or does not match its supported source pattern, the modification fails before changing anything and reports the reason. Other modifications still apply. See [refusal reasons](moving-crossing-equipment.md#refusal-reasons).

A modification may set `placement`, `active`, or both. Each is a separate operation. The modification accepts no `trackMarker`, `coverage`, `equipment`, or `starter` relationship. Changing placement or activity preserves the equipment's logical binding to its crossing controller, which continues to drive the same mast or bell.

`placement` can be fixed or `following`. A fixed placement uses the mast's or bell's map coordinates with the crossing controller at its map placement. The light and gate of a mast move and rotate together. The rest of the crossing stays put. If the whole setup moves, fixed equipment moves with the controller and following equipment stays relative to its track. Without a placement modification, equipment keeps its scene placement relative to its parent. **Remove modification** restores that placement. Rotating a bell has no effect on its sound.

`active` controls the mast's light object or the bell. The patcher reapplies `"active": false` on each load and keeps the equipment off through culling changes. Omit `active` to let the game control the equipment. Disabling a bell discards its audio clip. Enabling it again restores the crossing's loaded bell sound.

If a game-object culler lists the equipment itself, the patcher refuses `active` because the culler would override it. At Bryson Everett in Railroader 0.6.3, the culler lists each mast's parent, so the patcher can change mast activity there.

A crossing's game-object culler keeps its radius. A mast moved outside that culler's sphere gets a sphere of its own, as a moved [part](#child-object) does. The patcher removes the listed object above the mast from the crossing's culler list and gives that object a sphere that stands in for the culler's, with the same center and radius. The mast uses its own sphere, sized around the mast and the gate arm's position at that moment. The patcher returns both objects to the game's culling when the mast returns inside the crossing's sphere, the modification is removed or restored, or the patcher's state for the world ends. No culler switches a bell, and the patcher gives it no sphere.

After a change, the patcher checks the equipment's physical placement and activity. It also verifies that the crossing controller and every other object below it kept their physical placement and activity, and that each culling sphere is where the plan requires it. A difference fails the modification. The patcher restores the captured placement, activity, and culling membership. If it cannot verify the restoration, it blocks further operations on that mast or bell for the load. See [move or disable an existing crossing mast or bell](moving-crossing-equipment.md) for editing instructions and limits.

### Track marker

The patcher recognizes an object with one Generic `Track.TrackMarker`. The target `component` is `Track.TrackMarker`; set `structure` to `track-marker-v1`. The object must meet these requirements:

- It is not a milepost or a crossing pad. A Generic marker inside a crossing setup, such as a whistle sign, qualifies.
- No other component listens to the marker's location changes.
- A `Track.TrackRelativePosition` whose activity follows a track group activates this object itself, and no other component has replaced its activation callback.
- No loaded component other than that relative position has a direct reference to the marker. If the scan can't read a field that could reference a marker, it refuses every marker.
- No new-game car placement uses the marker.

A modification may set `markerId`, `relationships.trackMarker`, `placement`, `active`, or any combination. See [replacement ID](#replacement-id). For a marker that a progression controller or a map feature switches, such as `Sign Begin CTC Sylva`, `active: false` keeps the marker inactive through that switch. See [objects the game switches](#objects-the-game-switches).

A `trackMarker` setting writes the marker's serialized location and its named-location registration in the track graph. The patcher removes the registration under the marker ID, writes the location, and registers the marker at the new location when it is enabled and active. A detach leaves no named location. The patcher registers map labels below the marker with the map again, so their dimming follows the new location's track group. Placement moves the object root and refreshes its renderer cullers. It never changes the binding.

Before a change, the patcher checks the marker's registration. An enabled, active marker with a resolvable location needs exactly one registration at that location. Otherwise the marker needs none. After a change, the patcher checks the location, placement, activity, registration, and map labels' track group. A failure restores the captured state. Incomplete cleanup blocks further operations on the marker for the load. See [Repair a track binding](repairing-track-bindings.md) for editing instructions.

#### Markers with group-driven activity

When a marker object's `Track.TrackRelativePosition` makes its activity follow a track group, it subscribes to that group's event in the track graph. The group is the one containing the marker's bound segment. The game activates or deactivates the object with the group. For such an object:

- A `trackMarker` setting also moves that subscription: after the location change the patcher runs the relative position's own unsubscribe and observe steps, so exactly one subscription observes the new segment's group. A detach, or a location that does not resolve, leaves no subscription.
- `active: false` is an explicit disable. Before changing anything else, the patcher replaces the relative position's activation callback with one that keeps the object inactive. A later group activation can't turn the object on, even briefly, including when the patcher applies the modification again.
- An omitted `active` leaves the object's activity as it is. Without an explicit disable the game's group activates and deactivates the object. An explicit disable from another modification of the same object stays in place, whether that modification is in the same scene patch file or in another mod's scene patch file.
- The patcher refuses `active: true` because the track group controls the marker's activity. Omit `active` to let the track group control it.
- If you clear `active` or remove the modification in the native map editor, the explicit disable ends. The patcher observes the group again so the object's activity follows the group's current state.

After a change, the patcher also verifies the subscription count and the observed group. It checks that the object's activity follows the group or, if an explicit disable is in effect, that the object stays inactive. If any of these checks fail, the modification fails and the patcher restores the captured location, registration, subscription, placement, and activity, including whether an explicit disable was in effect. If the patcher can't verify the restoration, it blocks further operations on the marker for the load.

#### Markers with a duplicate marker ID

Removing a named location removes each registration under the same marker ID, even on another segment. A shared ID therefore blocks changes to activity, a `trackMarker` binding, or following placement before the patcher changes the object.

The holders are the loaded scene markers with the target's marker ID and every scene marker owning a registration under it, whether loaded or not. This rule applies to Generic markers and crossing pads. The failure is an invalid supplied definition. Its diagnosis names the duplicate marker ID and every holder, including each holder's activity.

The file's other modifications still apply, including a fixed `placement` of the same marker. The exception is a marker with a map label below it that caches a different track group from the one at its location. Correcting that cache would require registering the marker again. A value equal to the marker's current value changes nothing and still applies, such as `"active": false` on an inactive marker or the location the marker already has.

The duplicate marker ID doesn't cause a refusal if the same modification sets the target's `markerId` to a different, unused ID. The patcher applies the replacement ID first. The target's activity, binding, and following placement then apply under its own ID, and the other holders keep their registrations. A holder that keeps the shared ID needs `dependsOn` for its own activity, binding, or following placement. See [replacement ID](#replacement-id).

Setting `markerId` to the marker's current ID doesn't lift the refusal. The patcher doesn't count another holder's registration as the target's own, so that registration doesn't fail the pre-change registration check.

### Crossing pad

The patcher recognizes an object with one `Track.TrackMarker` of type `Crossing` or `Generic` and one `Track.TrackCurveMeshBuilder` with a mesh container and a mesh profile. Set `component` to `Track.TrackMarker` and `structure` to `crossing-pad-v1`. A pad target with `track-marker-v1` doesn't resolve, and a Generic-marker target never resolves to a pad.

Track-marker consumer rules allow two exceptions for pads. The pad builder can refer to the marker and a pad inside a crossing qualifies. The patcher refuses a pad whose activity follows a track group. An existing pad accepts `relationships.trackMarker`, `padLength`, `active`, and `markerId`. Use `relationships.trackMarker` to move it. Its track binding places it, so `placement` fails the whole modification. `padLength` rebuilds the pad around the marker's location. Omit `padLength` to keep the effective underlying length.

A `trackMarker` reference on a pad moves the marker's stored track location and its named location as for a Generic marker, then runs the game's pad generation. Generation rebuilds the pad mesh along the track at the new location and moves the culling sphere to the new bounds; the game's culling recomputes the mesh visibility on its next update. `{ "detach": true }` fails the modification before changing anything, because a pad without a location has no geometry; disable the pad with `"active": false` to hide it.

The game builds the pad from End A. When `end` is `b`, the patcher subtracts `distance` from the loaded segment's length and registers the pad from End A. The file keeps the original values. Other binding families use `end` as written.

When it builds a modified pad, the patcher records the curves within half the pad's length on either side of the marker location. In the native map editor, it checks those curves for pads in every scene patch file that it applied, including after native Undo and Redo of a track edit. If the curves change, the patcher waits until two checks show the same curves, then rebuilds the pad at the same track location. Applying or removing a pad modification also rebuilds the pad if the recorded curves differ from the current track.

After a change, the patcher verifies the track-marker rules. It checks that the current mesh comes from the mod's location and the pad's current position, and that the culling sphere encloses it. If the game generated the pad before the patcher observed it, the patcher generates the same mesh once on the first application. Later applications leave the current geometry alone.

If a check fails, the modification fails. The patcher restores the captured location, registration, and activity. It generates the pad again and checks that the mesh matches the captured one. Incomplete cleanup blocks further operations on the pad for the load.

One native journey on Railroader 0.6.2 with patcher commit `a282015` observed the pad Mg74 shift along the track after a rebinding, refusal of a missing segment and an out-of-range distance, native Undo and Redo, removal, and Save with a native map editor reload that reproduced one modification and one registration. A second journey with commit `ab2816f` measured that the rebinding changed the pad's vertex hash and moved its culling sphere 0.993 meters along the track while the sphere stayed aligned with the new bounds, and that native Undo and Remove modification restored the original vertex hash, bounds, and culling sphere exactly. A pad that uses a duplicate marker ID follows the rule under Markers with a duplicate marker ID. See [rebind a crossing pad and regenerate its geometry](rebinding-crossing-pads.md) for editing instructions and limits.

### Milepost

A milepost needs one `Helpers.MilePost`, its Generic `Track.TrackMarker`, and its `Helpers.TextSynchronizer`. Use `Helpers.MilePost` as `component` and `milepost-v1` as `structure`. Generic track marker identities can't target a milepost. The track-marker consumer rules allow the milepost to refer to its own marker and listen for changes to its location. The object must have no missing script or `Track.TrackCurveMeshBuilder`. The modification can set `relationships.trackMarker`, fixed or `following` placement, `active`, and `markerId` independently.

A `trackMarker` setting writes the milepost marker's stored track location and its named location as for a Generic marker, including the track-group subscription when the milepost's activity follows its track group. A detach leaves no named location. Placement moves the milepost root and refreshes its renderer cullers without changing the binding. `active: false` is an explicit disable. For a milepost whose activity follows its track group, `active: true` is refused before mutation, as under Markers with group-driven activity.

These settings never change the milepost's model, mile value (`mileage`), prefix, origin flag, or displayed text. They never recalculate a mile value. The first time something asks a milepost for its origin, the game caches the origin milepost object for that prefix. The cache stores only the object. It doesn't store the location. After a placement or binding edit, an existing entry still refers to the same object and an absent entry stays absent.

After a change, the adapter verifies the track-marker rules and checks that the prefix, origin flag, mile value, displayed text, model, and origin cache entry match their values before the change. It checks rendered texts only if the milepost was active before the change, because text that has never been awake fills in when the milepost first becomes active. A difference fails the modification and restores the captured location, registration, subscription, placement, and activity. If the restored milepost state still differs from the captured state, the patcher reports incomplete cleanup and blocks further operations on that milepost for the load.

If a game build does more than call an empty `UpdateMileage` when the marker's location changes, the patcher can't safely apply the milepost capability. The game checks a milepost with a broken binding after the patcher applies its modifications, so a repaired milepost causes no warning. See [Reposition or rebind a milepost](repositioning-mileposts.md) for editing instructions and duplicate marker ID limits.

### Crossing

The patcher recognizes an object with one `Track.Crossings.GradeCrossingController` and at least one circuit in its circuit list. Each circuit uses an approach A span, an island span, and an approach B span. Each span has an ID. Set `component` to `Track.Crossings.GradeCrossingController` and `structure` to `crossing-coverage-v1`. A modification may set a `placement` (fixed or `following`), `relationships.crossingCoverage`, and `relationships.crossingBell`. The patcher refuses `active` or `trackMarker` before changing anything.

A `placement` moves the grade-crossing setup as a whole. The masts and bell keep their placement relative to the controller, including any mast or bell with its own fixed placement and any duplicated mast that joined the controller. A mast or bell with a following placement stays on its track instead. Crossing pads, whistle signs, and detection spans keep their map placement. The circuits and their detection spans don't change, so the crossing detects the same tracks. The patcher refreshes the culling spheres as it does for a [group](#group). It registers each ground mask at or below the controller again at its holder's placement.

After moving the whole setup, the patcher checks the controller's placement. It verifies that the objects that moved kept their placement relative to the controller, and that the objects that stayed put kept their map placement. Each enabled culler's sphere must be at its culler. If a check fails, the modification fails and the patcher restores the captured layout. Incomplete cleanup blocks further operations on the crossing for the load. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup) for editing instructions and limits.

When the patcher first observes the crossing, it records the circuits and their native detection spans. Every detection span from the map must already be registered by its ID.

For a selected circuit, the patcher creates three disabled owned spans under a root that isn't saved. It sets their IDs and endpoints, then enables them so the game's track span lifecycle registers them. The circuit then refers to those spans. Repeated application reuses matching owned spans. Detaching a circuit removes it from the controller's circuit list but keeps its references to the map's own detection spans. From its next pass, the controller evaluates the remaining circuits in their native order.

A detection addition gets a new circuit set with three owned spans, built the same way. Added sets go at the end of the controller's list. The patcher remembers each set by its identity. If a new adapter is later created in a world that still contains that set, it reconciles the existing set without building another. The patcher disables and destroys owned spans that no circuit uses. Disabling them removes their registrations.

Before changing anything, the patcher checks that the controller evaluates only its native circuits in native order, followed by the added circuits. Each native circuit must use the map's own detection spans for that circuit or owned spans, and every detection span from the map must stay registered.

After a change, the patcher checks those rules and verifies each circuit's coverage. The controller must keep exactly the intended additions and their registered spans. If a check fails, the patcher restores captured coverage and removes partly built additions. If any owned spans remain after cleanup, the patcher blocks further crossing operations for the load.

The native map editor's Save does not write the controller's references, added circuits, or owned spans. Each load rebuilds them from the scene patch file. See [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md) and [add detection for extra tracks at an existing crossing](adding-crossing-detection.md) for editing instructions and limits.

The editor records a crossing bell choice on the controller as `relationships.crossingBell`. It stores `none`, `default`, or a Bell definition identifier. The native map editor applies the chosen sound to the controller's own bell. It doesn't create another player.

### Crossing without signals

For crossings without signals, the patcher recognizes the object that contains the crossbucks and crossing pads. This object has no controller. Set `component` to `UnityEngine.Transform` and `structure` to `crossing-object-v1`. If crossings share a path, use `padMarkerId` to identify the crossing by its pad's marker ID.

A modification may set a `placement`, fixed or `following`. It moves the whole crossing. The crossbucks move together and keep their placement relative to each other, a crossbuck with its own placement included. The crossing pads stay where they are and keep their track bindings. For a duplicated crossing, the `placement` is where the patcher builds the crossing and where a later move puts it.

A modification with `active` is refused with `Disabling this crossing would take its pads off the track. Enable or disable its crossbucks separately.` Individual crossbucks and crossing pads keep their own targets. See [move a crossing as a whole](moving-scene-objects.md#move-a-crossing-as-a-whole) for editing instructions.

### Starter placement marker

A starter placement marker is a Generic `Track.TrackMarker` that a car placement in an active `Game.Progression.SetupDescriptor` reads. Use `Track.TrackMarker` as `component` and `starter-placement-v1` as `structure`. The marker needs an ID and can't be a milepost or crossing pad. Its activity can't follow a track group. Aside from a `Track.TrackRelativePosition` on the same object, no loaded component may refer to it or listen for its location changes. The marker accepts `starterPlacement`, `markerId`, `placement`, and `active`, but no `relationships`. It never resolves as `track-marker-v1`.

Setting a `starterPlacement` track location updates the marker's stored location and track registration using the Generic marker rules. The patcher registers the new location if the marker is enabled and active. Railroader still reads the stored location of a disabled marker when starting a new company game. The object keeps its placement and activity unless the modification sets those values.

The `wreck` setting writes the `wreck` field of the one `SetupDescriptor.CarPlacement` that reads the marker. If you omit `track`, the marker's location and registration stay as they are. Before changing anything, the patcher checks the track-marker registration rule. As with other track markers, it refuses the modification if another scene marker uses the same ID. After a change, the patcher checks the location and verifies the registration rule again. If a check fails, the modification fails and the patcher restores the captured wreck setting, location, and registration. Incomplete cleanup blocks further operations on the marker for the load.

The game reads the location and the wreck setting in `Game.State.CompanyModeSetup.Setup`, which runs when a new company game becomes active, after the world-load callback in which the patcher applies its scene patch files. The whole-cut check walks the track with the graph's own `LocationByMoving`, reads the segments' availability, and takes each cut's length from `StateManager.DescriptorsForIdentifiers` and `ConsistLength.OfDescriptors`, as the game's `TrainController.HandlePlaceTrain` does before `CanPlaceAt`. See [place a starter placement marker on the track](placing-starter-markers.md) for editing instructions and limits.

## Writing by the native map editor

The native map editor's Save writes indented UTF-8 JSON with line-feed line endings and no byte-order mark. It uses the canonical order below and writes one modification per edited object. A new modification's key depends on the object's first edit:

- `bind-<object name>` for a track-marker relationship.
- `cover-<object name>` for crossing coverage.
- `bell-<object name>` for a crossing bell sound choice.
- `starter-<object name>` for a starter placement.
- `follow-<object name>` for a following placement.
- `marker-id-<object name>` for a replacement ID.
- `place-<object name>` otherwise.

Save adds a numeric suffix to make the key unique. If the object name already starts with the prefix, Save writes that prefix once. The marker `starter-ewh-int2` therefore gets the key `starter-ewh-int2`. Save doesn't keep the source's whitespace or comments.

Reading a scene patch file leaves its order alone. When the file has an outstanding change, Save writes it in canonical order.

The scene patch file is Saved when its content equals the text last read or written. Texts that fail to parse must match exactly. In parsed texts, object members must match at every depth, in any order. If a modification's `dependsOn` holds an array of strings, the lists must match after an ordinal sort with duplicates kept. All other arrays must match in order. Strings, booleans, and null must match exactly. Numbers compare by value.

Numbers are equal when converting each value to the nearest IEEE 754 double gives the same result. For example, `1`, `1.0`, and `10E-1` are equal, as are two literals that differ only beyond double precision. In parsed texts, whitespace and comments don't affect equality. An edit that leaves equal content leaves the scene patch file Saved. The next Save writes nothing and leaves the file's bytes unchanged. If no scene patch file existed at load, it is Saved while it has no modification.

Save compares the disk file with the text last read or written. Reordering or changing spacing leaves their content equal. Choose a version if a value changed, the file fails to parse, the file was deleted, or a file appeared since the load found none. If the file needs repair, the editor verifies a backup before replacing it. For a deleted file, **Keep editor version** lets the next Save write the editor version without a backup.

The native map editor preserves unknown root fields and unknown modifications. It keeps the original text of each number it doesn't replace. For example, it writes back `0.10` or a number beyond double precision as written, even inside a modification you edited. Unknown fields in a modification, its target, its placement, or its relationships make that modification unsupported. The editor keeps it and refuses to edit or remove it.

The native map editor protects a scene patch file from overwrite in these cases.

- Its format version is missing, malformed, or unsupported.
- `modifications` is an array or any other value that is not an object.
- A modification key is empty or a modification is not an object.
- A property name repeats in any object.
- The file is for another map.
- Its numbers cannot be matched to their source text.

Format version 1 has no earlier released shape. The editor doesn't convert an array form of `modifications`. For a protected scene patch file, it shows the problem and offers to read the file again after you correct it outside the editor. You can also start fresh after making a backup. See [Recover a protected scene patch file](recover-scene-patch-files.md).

### Detecting an outside file change

The patcher checks the disk file against the text it last read or wrote, using the equal-content rules above. If the content differs, it offers **Use file version**, **Keep editor version**, and **Import**. Save gives the reason it is blocked until you choose.

Import compares the file on disk with the text last read or written. It also compares the session's scene patch file with its state at the start of the session. A Save during the session therefore creates no conflict by itself. Import checks the declared `formatVersion` before any other content. It keeps unknown members of the file and its modifications without executing them, and a later Save writes them unchanged.

The comparison runs when the game regains focus and when you click **Refresh** or **Save**. See [Edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md#choose-a-scene-patch-file-version).

### Construction segments

`constructionSegments` sets the construction segments of a rail bridge construction. Its construction controller (`Game.Mow.TrackConstructionScenery`) reads these track segments' construction state to show or hide the bridge's parts. This setting requires patcher 0.5.0 or later and supports two kinds of target:

- The group of a rail bridge construction that carries its controller: `World/Large Scenery/Bryson/Bridge 1` and `World/Large Scenery/Almond Bridge`, with `UnityEngine.Transform` as `component` and `scene-object-v1` as `structure`.
- A construction controller on an object of its own, `World/Large Scenery/Ela/Ela Bridge Scenery`, with `Game.Mow.TrackConstructionScenery` as `component` and `bridge-construction-scenery-v1` as `structure`. A modification can set a fixed or following `placement`, `relationships.constructionSegments`, or both. Placement moves the controller's helper marker without changing which parts it shows. The patcher refuses `active` before changing anything because disabling the controller would stop the objects it controls from following construction state.

| Setting | Meaning |
| --- | --- |
| Omitted | The construction keeps its native segments. |
| `{ "segments": [<segment ID>, ...] }` | Replaces the construction segments with exactly these segments. |
| `{ "detach": true }` | Fails before changing anything: a construction without segments has no meaning. |

`segments` lists at least one segment ID, each once, in any order. The native map editor's Save writes them in ordinal order. If a segment is missing from the loaded track, or more than one loaded segment carries its ID, when the world loads, the construction gets the IDs from the file, and **Problems** lists the segment. The modification's other settings still apply. In the editor, the patcher refuses a new list with such a segment and names it. The patcher never substitutes another segment. The modification fails on any other target, including a plate girder bridge or a part of a construction.

The patcher writes the segment IDs and gives the controller the segments that exist. If all segments exist and the controller is enabled, it updates visibility. Otherwise the parts keep their visibility, and a later update by the controller uses only the segments that exist. When all segments exist again in the Map Editor, the patcher updates visibility. After the write, the patcher verifies the IDs. It skips the write when the segments already match. If verification fails or the write throws, the patcher restores the pre-edit segments. Incomplete cleanup blocks further operations until **Recheck** verifies the state or the world reloads. Removing the modification restores the native segments.

At world load, the patcher defers the controller's update if a native segment is missing and any applicable setting supplies a complete set on the loaded track. The construction gets the last set in load order, even if a segment in that set is missing. The game runs a deferred update one frame after the patcher applies the scene patch files. In Railroader 0.6.3, Bryson Bridge 1 loaded without the stale-segment error after repair and showed or hid parts as the new segment's construction state changed. See [repair the construction segments of a rail bridge](repairing-construction-segments.md) for the cases where the native error still occurs.

### Canonical order

When Save writes the scene patch file, it uses this order:

- Scene patch file root: `formatVersion`, `sourceMap`, `modifications`, then unknown members.
- `sourceMap`: `mapId`, then unknown members.
- The keys of `modifications`, `circuits`, and `additions` are in ordinal order.
- A modification: `target`, `source`, `teleportName`, `markerId`, `partMarkerIds`, `partTrackLocations`, `relationships`, `starterPlacement`, `padLength`, `placement`, `dependsOn`, `active`, then unknown members.
- `target` and `source`: `scene`, `path`, `component`, `structure`, `padMarkerId`, `markerId`, `mapPosition`; in `source`, then `build`.
- `relationships`: `trackMarker`, `crossingCoverage`, `constructionSegments`, `crossingBell`.
- `constructionSegments`: `segments`, `detach`. The values of `segments` are in ordinal order when it is an array of strings.
- `crossingCoverage`: `circuits`, `additions`.
- `starterPlacement`: `setup`, `track`, `wreck`.
- An entry under `circuits` or `additions`: `approachA`, `island`, `approachB`, `detach`.
- A span: `from`, `to`.
- A track location, including a `trackMarker` reference and a `starterPlacement` track: `segment`, `end`, `distance`. A detach object contains only `detach`.
- For fixed `placement`, the order is `mode`, `position`, and `rotation`, followed by `separatePart` if present on an eligible part. For following placement, the order is `mode`, `anchor`, `offset`, and `rotation`.
- `anchor`: `type` first. A track location continues with `segment`, `end`, and `distance`; a track node with `node`. In an anchor whose `type` this version doesn't know, every other member follows `type` in ordinal name order.
- The values of a modification's `dependsOn` are in ordinal order, duplicates kept, when `dependsOn` is an array of strings; otherwise `dependsOn` keeps its source form, including the member order inside its items.
- Every other array keeps its source order.
- In every object, unknown members follow the known members, in ordinal name order. This applies at every depth, including inside unknown objects and inside the objects of unknown arrays.
- Every number that an edit does not replace keeps its source literal.

Ordinal order compares strings by their UTF-16 code units, one unit at a time. A string that is a prefix of a longer string sorts first. `B` sorts before `Z`, `Z` before `_`, and `_` before `a`. A character outside the Basic Multilingual Plane sorts by its surrogate code units, so it sorts before U+E000 to U+FFFF.

## Dependency minimum

List `crankyant/scene-patcher` under `dependencies.required` in the supplying mod's `Info.json`. The runtime skips the file if this entry is missing. In the native map editor, Save adds the entry or raises its minimum version.

| Scene patch file content | Minimum patcher version |
| --- | --- |
| Fixed placement only | `0.1.0` |
| Any modification with `active` | `0.2.0` |
| Any modification with `source`, a mod object, with or without `partMarkerIds` | `0.5.0` |
| Any modification whose target `structure` is `crossing-object-v1` | `0.5.0` |
| A location sign target other than the legacy Sylva location sign | `0.5.0` |
| Any modification whose target `structure` is `bridge-colliders-v1` | `0.5.0` |
| Any modification with `relationships`, a `Track.TrackMarker` target component, or target `structure` `track-marker-v1` | `0.5.0` |
| Any modification with `markerId` | `0.5.0` |
| Any modification with `active` whose target `structure` is `track-marker-v1` | `0.5.0` |
| Any modification whose `placement.mode` is `following`, whatever its anchor type and even when its target isn't loaded | `0.5.0` |
| Any modification whose target `structure` is `existing-crossing-mast-v1` or `existing-crossing-bell-v1` | `0.5.0` |
| Any modification with `relationships.crossingCoverage`, including a detection addition, a `Track.Crossings.GradeCrossingController` target component, or target `structure` `crossing-coverage-v1` | `0.5.0` |
| Any modification with `relationships.crossingBell` | `0.5.0` |
| Any modification with `relationships.constructionSegments`, or whose target `structure` is `bridge-construction-scenery-v1` | `0.5.0` |
| Any modification with `padLength`, or whose target `structure` is `crossing-pad-v1` | `0.5.0` |
| A modification with `Helpers.MilePost` as its target component or `milepost-v1` as its target `structure` | `0.5.0` |
| Any modification with `starterPlacement`, or whose target `structure` is `starter-placement-v1` | `0.5.0` |
| Any modification whose target `structure` is `scene-object-v1` | `0.5.0` |
| Any modification whose target has `padMarkerId` | `0.5.0` |
| Any modification whose target has `markerId` or `mapPosition` | `0.5.0` |
| A modification whose target `structure` is `child-object-v1` | `0.5.0` |
| A modification whose target `structure` is `spawn-point-v1`, or whose target has `Character.SpawnPoint` as its component and no `structure` | `0.5.0` |
| A modification with `UI.Map.MapIcon` as its target component or `station-map-icon-v1` as its target `structure` | `0.5.0` |

Fixed placement sets the base minimum. Other content can raise it as shown in the table, even if the target isn't loaded or its capability is unavailable on this build. The legacy Sylva location sign doesn't raise the pattern-based location sign dependency minimum.

Save writes `crankyant/scene-patcher >=<minimum>` with no upper bound. It keeps other constraints and any equal or higher minimum. If a constraint excludes the required minimum, Save reports the conflict and leaves the entry as it was.

If a target's `structure` names a capability incompatible with the running game build, the modification fails with that reason. Other modifications still apply. The patcher records failures during target preflight or a change for the current load and doesn't retry them during that load. If it can't verify cleanup after a change, it blocks later modifications that resolve to that target.

## Failure isolation

The runtime uses the following rules to isolate failures.

- The runtime skips the entire file if it can't read it, the version is unsupported, a property repeats, `modifications` isn't an object keyed by modification ID, or the scene target map doesn't match the loaded map context.
- An invalid value, a missing or ambiguous target, or a failed prerequisite stops that modification before it changes the object. Modifications that depend on it also fail, including those that depend on it indirectly. Independent modifications still apply.
- If a modification fails after a change starts, the patcher restores the state captured before changing anything, including relationships and detection additions, and checks the restoration.
- If the restoration check fails, the report names what still differs or couldn't be checked, such as a changed position or an owned span that may still be registered. The patcher blocks later modifications of the object until a world load rebuilds it.

Changes applied before a failure stay in place, and gameplay continues. The patcher evaluates the files again at the next world load. In the editor, **Recheck** lifts the block when the object agrees with the scene patch file. See [Retry after a failed edit](editing-placement-in-the-map-editor.md#retry-after-a-failed-edit).

## Application on each peer

The host and each client read `Data/scene-patches.json` from their installed copy of the mod and apply it locally. Each peer checks `sourceMap.mapId`, resolves the target, and checks its game capability. The peer converts `placement.position` from map coordinates through its own world origin. Format version 1 has no multiplayer fields.

A repeated world-load callback reconciles stored placement without adding offsets or retrying failed modifications. Loading the same map again, such as after re-entry or a reconnect, starts a new load attempt. An object the game kept retains its applied state and any block from incomplete cleanup. A rebuilt object receives the modification as new. The patcher removes only its owned state from the old object, such as a detection addition's spans.

Each new load attempt gives failed modifications another chance to apply. A cleanup failure appears on the peer where it occurred. Modification keys and addition IDs persist across attempts. In single-player, loading the same save again in one process rebuilt every modded object and added object, applying each modification once. Multiplayer still needs live verification.

In Railroader 0.6.3, the game's crossing controller computes detection on each peer and updates its light, gate, and bell keys. Whether those keys also reach other peers is unverified.

When a player leaves, loses the connection, or joins another session, that game returns to the main menu and unloads the map. Joining or reconnecting starts a world load on that peer. The patcher uses the `crossingCoverage` addition IDs to build each detection addition once. It also reapplies the bell choice and changes to existing masts and bells.

A crossing modification that fails on one peer leaves the other peers and the peer's other modifications alone. The crossing behavior during a multiplayer reload and after a local failure still needs live verification.

## Minimal example

Use the ID of the loaded map or one of its layers for `sourceMap.mapId`. For example, `rr/bushnell-whittier` names the base-game map.

```json
{
  "formatVersion": 1,
  "sourceMap": { "mapId": "rr/bushnell-whittier" },
  "modifications": {
    "place-object": {
      "target": {
        "scene": "BushnellWhittier-MapManager",
        "path": "World/Signs/Loc: Sylva Int",
        "component": "Helpers.Culling.RendererCuller",
        "structure": "location-sign-v1"
      },
      "placement": {
        "mode": "fixed",
        "position": [12.0, 2.0, 3.0],
        "rotation": [0.0, 0.0, 0.0, 1.0]
      },
      "dependsOn": []
    }
  }
}
```

## Transform gizmo editing

A completed [transform gizmo gesture](using-transform-gizmos.md) records the same fixed placement as numeric editing. Position uses map coordinates and rotation uses quaternion order. The preview stays in the editor. Logical bindings stay as they are.

For an object following a track, the editor records the gesture as a new `offset` and `rotation` relative to the same track. Save writes the scene patch file in canonical order and updates the dependency. Undo and Redo use native history.
