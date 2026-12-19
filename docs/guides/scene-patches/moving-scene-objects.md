<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable a group and its parts

Use Scene Patcher to move, rotate, disable, or restore a group such as a platform, lamp, sign, or small building. To change one part, such as a sawmill jetty or a station lamp, select its own row.

Moving a group carries its member parts, colliders, and culling spheres with it. Each part keeps its activity. Editing a part changes that part and the objects below it. The top scene object and other parts stay in place.

The scene holds these groups. Use the native map editor for Props, native masks, and other data in `Map.json`. Group edits need patcher 0.5.0 or later. Save sets the dependency minimum from the scene patch file. See the [dependency reference](scene-patch-file-v1.md#dependency-minimum).

## Which groups are listed

Find each group under its category in the outliner. See [selecting in the world](select-world-targets.md). A top scene object can sit below a folder of groups, such as `World/Roads Barkers/1932 Chevy Truck LP`. Under `World/Large Scenery`, look for objects below each place, such as `World/Large Scenery/Bryson/Bryson House Track`. `World/Large Scenery/Almond Bridge` is itself a top scene object because it holds one rail bridge construction. See [rail bridges outside Ela](#rail-bridges-outside-ela).

Scene Patcher lists a group if the scene stores it, it has a renderer, collider, light, storage pile, or log pond at or below its top scene object, and no other family claims it.

- Objects without a renderer, collider, light, storage pile, or log pond. A spawn point under `World/POIs` has its own **Spawn point** family; see [move player spawn points](moving-spawn-points.md).
- Visual effects, such as the fireflies under `World/Environment Effects`.
- A folder that only contains groups, such as `World/Large Scenery/Bryson/Bryson Yard`, has no row. Each of the 13 yard lamp posts has its own group.
- `Almond/Cube`, which has no model or game function.

A group contains scene objects below its own top scene object. Moving it leaves nearby native map data in place. Use the native map editor to move Props, tanks, conveyors, and terrain masks from `Map.json`. For example, the coal and oil tanks beside `Bryson Oil` and the conveyor beside `Coal & Oil` at Andrews are Props.

Some game logic limits which edits a group can take. Check **Supported edits** on the **Object** tab. Groups with scene ground masks have their own rules. See [buildings with ground masks](#buildings-with-ground-masks) and [road bridges](#road-bridges).

A group that holds a station click spot, map icon, spawn point, crossing pad, or a construction controller outside a rail bridge can have limited or unavailable placement edits. Check its **Placement** tab for the reason. Edit a spawn point or crossing pad through its own family when available. See [groups with track markers](#groups-with-track-markers) for groups that hold markers. The outliner marks a group with no supported edits as `inspection only` under its category or **Unclassified**. It lists no parts for that group.

## Which parts are listed

Expand the group to see its parts in alphabetical order. Each row shows the path from the top scene object, such as `Jetty / Piece (2)`. Search the full label to include the group name, as in `Whittier Saw Mill / Jetty / Piece (2)`.

A part is a scene object at any depth below the top scene object. It must be saved in the scene and have a renderer, collider, light, storage pile, or log pond at or below it. A saved object with a scene ground mask also qualifies. Moving one part carries parts below it.

Some objects belong to an existing row or are outside the inventory.

- Siblings with the same name share a path and have no unique identity. Scene Patcher leaves them and their descendants out of the outliner.
- Detail levels such as `LOD0` and `LOD1` below a lamp belong to the object with the LOD group.
- If an object only holds a simple culler, such as `Bryson House Track / Culled`, select the listed parts inside it. Their names include the culler's name. A group with a culler on its top scene object, such as Sylva Culled, keeps its own row and lists its models as parts. A modification that names a culler-only object can't apply, but the file's other modifications still can.
- Objects the game moves, such as the Bryson depot clock hand or a lantern flame that turns toward the camera, move with the group. They and their descendants have no part rows.
- Scene Patcher leaves out runtime-created objects and objects listed by another family. It also leaves out objects without a renderer, collider, light, storage pile, or log pond, unless they hold a scene ground mask.

## Move a group in the native map editor

Scene Patcher finds the largest set of parts within 373 meters of each other and breaks ties by the game's hierarchy order. Parts whose track binding sets their placement stay on the track and don't count toward that range. Parts outside the set appear in separate rows. The **Object** tab identifies them as separate parts. Each keeps its group's category and keeps its own kind if it shares that category. Otherwise, it takes the group's kind. For example, a `Jetty` moved away from Whittier Saw Mill stays under the saw mill's category. A mod object made from a separate part uses the same category and kind. Moving a part keeps the group's category and kind.

If only one part is in range and the top scene object has no renderer, collider, light, storage pile, or log pond of its own, the group can dissolve. Geometry with no part row, such as the loader machinery of `Coal Loader` at Robinson Gap Mine, counts as the top object's own geometry. A track-placed marker can also keep the group together with one other part. A group with no in-range parts keeps its row.

The rule applies to the map's placements and to your edits. For example, `Sylva Signs` holds just `Yard Limit Trackside`. If a group dissolves, find its remaining part and separate parts under the group's category as individual **Scene object** rows. Select each one directly in the outliner or world. **Part of** and **Select group** no longer appear.

The game still moves the in-range part with the top scene object, so a saved group modification still applies. The part's **Changes** tab lists that modification. **Remove modification** on the part removes the group's modification and the part's own. **Retry** on **Changes** can retry pending terrain from the group's modification.

1. In **Scene Patcher**, click **Refresh** and select the group in the outliner, for example `Bryson House Track`. You can also click **Select in world** and [select its world marking](select-world-targets.md). Under **Identity**, the **Object** tab shows `UnityEngine.Transform` and `scene-object-v1`. **Use in the game** describes its decorative role.
2. Click **Focus** in the command band to see the group.
3. On the **Placement** tab, enter a position in map coordinates and a rotation in degrees in the six **Numeric** fields. Click **Apply**. You can also use [**Gizmo**](using-transform-gizmos.md) or [**Snap**](snapping-to-track.md). If a ground mask blocks the move, see [buildings with ground masks](#buildings-with-ground-masks).

For a group with parts that move with it, the **Placement** tab shows **Group center**, the center of those parts, like the native gizmo's **Center** setting. The scene patch file and the **Changes** tab record the group's **Pivot position**, where its top scene object stands, so the two values differ.

Moving a group carries its top scene object and member parts. A part that moves with its group stays **Unchanged**, and its **Changes** tab names the group's modification. Separate parts stay at their map positions. For Save, Undo, Redo, and **Remove modification**, see [edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md). Removing this mod's change restores the placement from the loaded map and leaves other mods' values in effect.

If the group can't move, check **Supported edits** on the **Object** tab for the reason, such as a hierarchy path that doesn't identify one group.

## Disable or enable a group

On the **Object** tab, click **Disable** to hide the group members and switch off their colliders. Separate parts keep their activity. The game can still switch the top scene object and its descendants. Each part keeps its own **Enabled** setting. To restore the group, click **Enable**, use Undo, or remove the modification.

If the top scene object has a simple culler and the group has no separate parts, disabling the group pauses the culler. Enabling the group resumes it.

## Move or disable a single part

1. Select the part's outliner row, for example `Bryson House Track / Ramp`. On the **Object** tab, **Identity** shows `UnityEngine.Transform` and `child-object-v1`. **Use in the game** describes its decorative role.
2. On the **Placement** tab, enter the **Numeric** values and click **Apply**, or use **Gizmo**, **Snap**, or **Follow**. A ground mask can block the move. To switch off the part, click **Disable** on the **Object** tab.

A part can join the group if it's within range of every other member. Check the footer after a move to see if the part separated or rejoined. If a move leaves one part in the group, the group may [dissolve](#move-a-group-in-the-native-map-editor). The outliner, **Part of**, **Select group**, and **Select in world** update after you finish the edit. The part stays selected. Undo, Redo, and **Remove modification** also update the group. Members move with the group, and separate parts keep their map placement. Save records membership independently of key order and load order.

Click **Remove modification** to restore the part's unmodified placement and its membership in the map. A member returns to its placement relative to its parent, which stays where it is. A part outside the group returns to its unmodified map placement.

When a game culler switches a part on and off by distance, **Disable** is unavailable because the culler can override it. Placement edits keep the culler's control over the part's activity.

## Groups with track markers

Expand a group in either outliner view to see its track markers. Each sign keeps its **Generic track marker** family and its own edits. To inspect the group from a sign, click **Select group** beside **Part of** on the **Object** tab.

Select the group to [move or rotate its parts and fixed markers together](#move-a-group-in-the-native-map-editor). The signs in `Bryson Signs` and in `Signs` at Ela are too far apart to form a group. `Sylva Signs` holds one sign. In all three cases, edit each sign through its own row. Moving a marker keeps its segment, end, and distance. To put the binding on a different track, see [repair track bindings](repairing-track-bindings.md).

A following marker or part stays relative to its track while the group moves around it. A crossing pad also stays on its track. To make a following object move with the group again, select it. On **Placement**, click **Follow**, then click **Stop**. See [follow a track](following-track.md).

A group or part containing track markers can't take an activity edit. Disabling it would remove its markers from the track. The same restriction applies to an `active` value in the scene patch file. To switch off one marker, select it in the **Generic track marker** family.

The group's move records its placement and keeps each track binding.

## Industry props and storage piles

You can move or disable decorative buildings and storage piles to make room for additional track. Cars still load and unload on the industry's native track spans. In Railroader 0.6.3, Connelly loaded on its original spans with a moved pile and its building and storage groups disabled.

- **Industry props** lists decorative groups such as `Bryson Coal Dealer`, `Whittier Saw Mill Culled`, and `Mine 1` at Hewitt. **Loading docks** lists low docks at loading or unloading tracks, such as `Bryson House Track` and `Grain Elevator` at Andrews. Check **Use in the game** on the **Object** tab for how the industry uses its native track spans.
- **Storage display** lists the piles at `Andrews Snowbird Paper`, `Sylva Paperboard`, and `Connelly` in groups. Each pile has a part row, such as `Connelly / Log Pile L1a` or `Andrews Snowbird Paper / Pulpwood Piles / Pile (3)`. Move a pile from its row or move all piles from the group row.

On a pile's **Object** tab, **Use in the game** names the storage, for example pulpwood. The game links the pile to storage by ID. Moving the pile carries its logs, collider, and culling with it. It keeps filling and emptying at the new position. Disabling the pile hides it and keeps the storage.

To change where cars load or unload, edit the industry's track spans in the native map editor. Moving the building or pile leaves those spans and their delivery points in place.

Move or disable `Coal Loader` at Robinson Gap Mine under **Industry props**. This group is decorative. The game transfers coal between the industry's native track spans, so the loader's position and activity don't affect loading. Its **Use in the game** text is the same as for other decorative groups.

## Lake surfaces

To fit a changed river or track, move, rotate, or disable its lake surface. `Fontana Lake (1)` and `Fontana Lake (2)` below `World/Rivers` are lake surfaces under **Water**. `Whittier Log Pond`, under **Storage display**, has a lake surface and a log pond.

Use the native map editor for lake masks and rivers from `Map.json`. The native mask shapes and colors the terrain and stays in place when you move the scene's lake surface. Edit the mask separately to reshape the ground under the water.

`Whittier Log Pond / Whittier Saw Mill Log Pond` is the lake surface and `Whittier Log Pond / LogPond` lays out the stored logs in the water. Move the group to move both, or select a part to move it alone.

On the **Object** tab of the `Whittier Log Pond` group or its `LogPond` part, **Use in the game** names the storage. The game links the pond to that storage by ID. A move carries the culling sphere and asks the game to lay out the logs at the new position. Disabling the group or pond leaves the stored logs in the industry.

A Fontana lake has one object row and no parts. Moving it carries its renderer culler's sphere.

If a lake surface is in a static batch, the game would still draw the water at the old position. Scene Patcher refuses placement but offers **Disable** and **Enable**. To see whether the game uses a static batch, check **Dependencies** on the **Object** tab.

## Buildings with ground masks

A scene ground mask shapes the ground and vegetation under its object. Under **Stations**, flag stops with a mask include `Alarka Jct Station`, `Cochran flagstopstation`, `Ela flagstopstation`, `Nantahala Station`, `Rhodo Station`, `Topton Station`, and `Wilmot Station`. Depots include `Alarka Depot`, `Almond Depot`, `Sylva Depot`, and `Southern Combination Depot` at Whittier. These objects use the **Group** family.

Each group has a `Mask` part with a `RectangleMapMask`. Its **Dependencies** explains that the mask flattens the ground and moves with the part. On the top scene object and on parts above `Mask`, **Dependencies** names the mask part and **Use in the game** describes its effect.

Moving the object with the mask asks the game to register the mask once at the object's new center and rotation, then rebuild terrain and vegetation at both positions.

To check the rebuild, open **Changes** and look under **Terrain**. A group edit such as **Disable** also appears on the `Mask` part, with the group's name. Click **Retry** if a rebuild stops. Save is separate from terrain generation. If a rebuild takes more than 30 seconds, Scene Patcher lists the finished and pending positions. It tracks only the tile containing the mask's center. See [limits](#limits) and [retry terrain output](moving-location-signs.md#when-the-terrain-output-does-not-complete).

If a bridge, milepost, crossing pad, station map icon, or spawn point holds a scene ground mask, moving it carries that mask too. This applies to masks on the object or its descendants, including flattening masks. Check **Terrain** on **Changes**. These families have no masks on the Railroader 0.6.3 base-game map.

A member part keeps its mask when you move its group, even if the part has its own placement. Disabling a group or part should release the mask. Enabling it should register the mask again. Scene Patcher verifies both transitions and fails the edit if the registration doesn't match the activity. It also checks the mask after **Undo**, **Redo**, restoration, or **Remove modification**. The registration transitions still need a native game check.

In Railroader 0.6.3, these station masks flatten the ground to one height. To move the mask, use **Gizmo**, **Snap**, **Follow**, or **Numeric** on the group, `Mask`, or a part above it. You can also enable or disable each of these objects. After a move, the game rebuilds the terrain tiles from base heights and registered masks. The old position loses the mask and the new position flattens. **Undo**, **Remove modification**, and restoration after a failed edit put the mask back and trigger both rebuilds again. On world load, the saved scene patch file places one mask registration on its holder.

If the game build doesn't let Scene Patcher read the ground mask, the group and its parts can't move or change activity. Check the refusal for the reason.

Hemingway flagstopstation has a Generic marker on its top object, so find it in **Generic track marker**. Moving the marker also moves the mask that flattens the ground. The family has no part rows, so look under **Dependencies** on **Object** for the mask's holder. Other track marker objects also carry their own and their children's masks when they move. If the child is a `Loc:` location sign, moving the location sign itself also moves its mask.

Progression switches `Cochran flagstopstation`, `Alarka Depot`, `Alarka Jct Station`, and the `Hemingway flagstopstation` marker when the map loads or industries change. To keep one of these objects off even as progression advances, click **Disable**. The **Object** tab and footer show an amber warning that your disable overrides progression.

Use **Enable**, **Clear activity**, Undo, or **Remove modification** to return the object to its current progression state. When progression keeps the object off, **Enabled** explains that the game switched it off. If **Disable** is unavailable, its tooltip explains why Scene Patcher can't keep the object off. In Railroader 0.6.3, Cochran station stayed disabled after the Alarka Branch progression milestone and after Save & Quit and reload. See [objects the game switches](scene-patch-file-v1.md#objects-the-game-switches).

## Buildings with lanterns and doors

Find these buildings under **Trackside props**. Each has an object you can use in the game.

- `Bryson Section House` has a trainman's lantern, `Bryson Section House / TrainmanLantern`, that switches on and off.
- `Bryson Tower Chance Clayton`, the tower at Bryson, has a lantern, `Bryson Tower Chance Clayton / Culling Container / TrainmanLantern`, and a name sign with its text on the part `Bryson Tower Chance Clayton / Culling Container / Sign-Station / Text`.
- `Bryson Turntable` and `Roundhouse 3` at Dillsboro are roundhouses. Each stall, such as `Bryson Turntable / Roundhouse / Stall (2)` or `Roundhouse 3 / Stall (1)`, has doors that open and close.

Move or disable the group or part using its outliner row. After a move, click the lantern or door at its new position to check that it works.

The game stores lantern and stall door states under the building's ID. Moving the object keeps those states. In Railroader 0.6.3, the Bryson Section House lantern and Bryson roundhouse doors worked after moving and kept their states after Save & Quit and reload. Disabling the object that stores the state, or an object above it, stops the game tracking that ID. A save while it is disabled can lose those states.

Check **Use in the game** on the group's or part's **Object** tab.

- A lantern lists its saved key and says that you can click it to switch it on or off. Moving the group or part keeps that state.
- A stall says you can click its doors to open or close them. Moving it keeps the door state.
- The object that stores the toggles names their saved ID. The tower's group lists the ID because its culler-only holder has no row.
- A group or part above the state holder warns if disabling it can lose saved states. `Bryson Turntable` is one example.
- A group or part gives the count of interactive objects below it.
- The tower's name text moves with its part.

To move a stall with its walls, roof, and doors, use the stall's row. The door animator, such as `Stall (2) / Roundhouse Modular A Stall`, has no row of its own. Edit the turntable and its tracks in the native map editor.

## Rail bridges outside Ela

To align a rail bridge with moved track, look under **Bridge** > **Rail bridges**. Alongside `Ela Bridge`, you can find these groups.

- `Bridge 1` at Bryson, with its parts `Bridge 1 / Abutments` and `Bridge 1 / Steel` and the objects below them.
- `Almond Bridge`, the top scene object at `World/Large Scenery/Almond Bridge`, with its parts `Almond Bridge / Abutments` and `Almond Bridge / Steel`. The top scene object carries the bridge's construction controller and culler, so the abutments and steel are parts of one group.
- `Plate Girder Bridge` at `World/Large Scenery/Plate Girder Bridge`, with its five panels, its two end sections, and the six models in each end section as parts.

Moving a bridge carries its colliders and culling. Scene Patcher checks the colliders' shapes and enabled states. It compares physics bounds for box, sphere, and capsule colliders. It also checks that nearby generated trestles stay in place. A track component or generated trestle on the bridge prevents editing it.

Move the track in the native map editor. It keeps its trestle or steel flags. To make the bridge or a part follow the track, place it under the rails and use [**Follow**](following-track.md). If you first use **Snap**, check alignment and adjust it before starting **Follow**. The bridge keeps its position and rotation relative to the track.

1. In the native map editor, move the track that the bridge carries.
1. In **Scene Patcher**, select the bridge under **Bridge** > **Rail bridges** and [move the group](#move-a-group-in-the-native-map-editor) under the track. To move only the steel or abutments, select that part.
1. Click **Save** in the native map editor.

### Construction segments

Bryson Bridge 1 and Almond Bridge have construction controllers. **Use in the game** on the **Object** tab names the segments these controllers read by ID. In Railroader 0.6.3, changing the construction state of a replacement segment at Bryson Bridge 1 hid and restored its parts. A plate girder bridge has no controller and its **Use in the game** describes it as decorative.

On the **Connections** tab, **Observed bindings** lists each construction segment. A track split or replacement can leave an ID that no longer exists. The construction's top scene object then shows a problem and the outliner marks it with `!`. In Railroader, deleting a segment of Bryson `Bridge 1` left its parts visible and caused an error at world load. To clear the problem, click **Repair construction segments** under **Detected problems** and [set the construction segments](repairing-construction-segments.md).

### Disable an object that the construction switches

You can disable a rail bridge's top object or an individual part. When the construction controller would switch it on, the object stays off and the **Object** tab and footer show an amber warning. To return control to the construction controller, click **Enable** or **Clear activity**. In Railroader 0.6.3, disabled steel on Almond Bridge stayed off when its segment reached Complete.

If you move a part outside its culler's sphere, it gets [its own culling sphere](#what-the-patcher-checks). A part under construction control still follows the controller's activity.

## Road bridges

Find road bridges under **Bridge** > **Road bridges**. Each group contains the deck, abutments, and other parts.

- `Almond Road Bridge` and `Whittier Haywood Road Bridge` below `World/Large Scenery`.
- `Concrete Road Bridge - 20m` below `World/Roads Bryson`, and `Concrete Road Bridge - 60m` under the `World/Roads Bryson/US19 Gov Island` object.
- `Dillsboro Haywood Road Bridge`, `Dillsboro Road Bridge 1`, `Dillsboro Road Bridge 2`, and `Old Home Town Road Bridge` below `World/Roads Dillsboro`.
- `Sylva Road Bridge`, `Sylva Road Bridge 20m`, and `Sylva Road Bridge 20m (1)` below `World/Roads Sylva`.
- `Concrete Road Bridge - 20m` and `Whittier Road Bridge` below `World/Roads Whittier`.
- `Wilmot Road Bridge` below `World/Roads Wilmot`.

Edit the road in the native map editor first. The bridge and its parts support fixed placement and **Follow** on the **Placement** tab.

1. In the native map editor, move the road that the bridge carries.
1. In **Scene Patcher**, select the bridge under **Bridge** > **Road bridges** and [move it to the new road position](#move-a-group-in-the-native-map-editor). To move only one part of the bridge, select that part.
1. Click **Save** in the native map editor.

Moving a road bridge carries its colliders and its renderer culler's sphere. The sphere keeps its radius. Scene Patcher checks collider shapes, enabled states, and the bounds of box, sphere, and capsule colliders after the edit.

A road bridge can have a `RectangleMapMask` along its length. In Railroader 0.6.3, the scene uses it to keep trees off the deck. To find the object that holds it, check **Dependencies** on the **Object** tab. **Use in the game** describes the mask, the decorative bridge, and the native road.

Moving the bridge asks the game to register the mask once at the bridge's new center and rotation, then rebuild terrain at the old and new positions. See [buildings with ground masks](#buildings-with-ground-masks). Check **Terrain** on **Changes** and click **Retry** if a rebuild stops. Moving a part keeps the top object's mask in place. Disabling the bridge releases the mask and enabling it registers the mask again. See [limits](#limits).

Two bridges differ:

- The mask of `Old Home Town Road Bridge` also flattens the ground. It moves with the bridge, and the game rebuilds the terrain at both positions, as with the station buildings.
- The mask component of `Whittier Road Bridge` is disabled in the scene. It has no registration, so the bridge moves without a rebuild and without terrain output. Its **Dependencies** name no ground mask, **Use in the game** names no terrain, and the **Changes** tab shows no **Terrain** section for it.

The 60-meter bridge at US19 Gov Island is separate from the grade-crossing setup beside it. Both are under `World/Roads Bryson/US19 Gov Island`. When you move the bridge, the crossing, its masts, and its bell stay where they are. See [move existing crossing equipment](moving-crossing-equipment.md).

Dillsboro has two separate smoke decals. `World/Roads Dillsboro/Bridge Smoke Decal Projector` is 9 m from `Dillsboro Road Bridge 1`, and `Bridge Smoke Decal Projector (1)` is 4 m from `Old Home Town Road Bridge`. They can darken the bridge above the track. Scene Patcher leaves decal projectors out of the outliner because they have no renderer, collider, or light. The projector stays in place. At Dillsboro Road Bridge 1, the soot disappeared after the bridge moved and returned on Undo.

## Crossbucks at unprotected crossings

To find a crossbuck, search for its crossing and expand the row under **Grade crossing**. For example, `Sign-Crossing0 (1)` appears with the pads below `Crossing Unprotected - Bryson Everett`. A crossing name may recur across places, such as `Crossing Unprotected - Robbinsville` at Andrews and Topton. Check the row's tooltip for the full path, such as `World/Roads Andrews/Crossing Unprotected - Robbinsville/Sign-Crossing0 (1)`. A crossbuck has one group row for its model and detail levels.

To reposition a crossbuck after editing the road or track, see [move a group](#move-a-group-in-the-native-map-editor). It accepts fixed placement or **Follow**. Use **Enabled** to [change its activity](#disable-or-enable-a-group). The pad, whistle signs, and other crossbuck keep their positions and edits. To change one of those, see [rebind a crossing pad](rebinding-crossing-pads.md) or [repair track bindings](repairing-track-bindings.md).

Moving a crossbuck carries its renderer culler's sphere and keeps the sphere's radius. Disabling the crossbuck releases the sphere. Enabling it registers the sphere again.

Check **Use in the game** on the **Object** tab. The crossbuck is decorative. The auto engineer uses the crossing's pad marker to sound the horn, and a crossbuck edit leaves that marker in place.

### Crossings that share one path

Three unprotected crossings below `World/Roads Bryson/Old River Rd` share the name `Crossing Unprotected`. Their crossbucks share a path, so the file uses the crossing's pad marker ID to tell them apart. The IDs are `Mbkd`, `M0sh`, and `Mgdu`. Use `padMarkerId` alongside the path.

```json
"target": {
  "scene": "<scene from the inspected identity>",
  "path": "World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)",
  "component": "UnityEngine.Transform",
  "structure": "scene-object-v1",
  "padMarkerId": "Mbkd"
}
```

Each crossing has its own `Crossing Unprotected` row with its crossbucks and pad. Inspect a crossbuck to see a name such as `Sign-Crossing0 (1) at Crossing Unprotected in Old River Rd (pad marker Mbkd)`. Under **Identity**, check **Pad marker ID**. **Copy ID** includes `padMarkerId`. A missing or unmatched key can't identify one of the shared-path crossbucks. Omit the key when the path already identifies a unique crossbuck.

### Move a crossing as a whole

Select the crossing's own outliner row to move its crossbucks together. Each keeps its placement relative to the others, including a crossbuck you adjusted separately. The pad bindings keep the pads where they are. This works for map crossings, mod objects, and crossings that share a path.

1. Select the crossing's row. Its crossbucks and pads appear beneath it in the outliner.
1. On the **Placement** tab, use **Numeric**, **Gizmo**, or **Snap** to [move or rotate it](#move-a-group-in-the-native-map-editor). Use **Follow** to keep it aligned with a track. The tab and gizmo use the center of the parts that move together. The world frame and square marker include the pads. See [what an object frame includes](select-world-targets.md#what-an-object-frame-includes).
1. To change activity, inspect and enable or disable each crossbuck separately. Disabling the whole crossing would take its pads off the track.

To move only one crossbuck, select its row and [move it as a group](#move-a-group-in-the-native-map-editor).

Placement sets where a duplicated crossing is built. Later edits can move it again. The file identifies a crossing object by the structure `crossing-object-v1`. See [crossing without signals](scene-patch-file-v1.md#crossing-without-signals).

## Write the modification by hand

Click **Copy ID** in the command band. Use the identity to add a modification with a key of your choice under `modifications` in `Data/scene-patches.json`. See [scene patch file v1](scene-patch-file-v1.md).

```json
"move-bryson-house-track": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Large Scenery/Bryson/Bryson House Track",
    "component": "UnityEngine.Transform",
    "structure": "scene-object-v1"
  },
  "placement": {
    "mode": "fixed",
    "position": [0.0, 0.0, 0.0],
    "rotation": [0.0, 0.0, 0.0, 1.0]
  },
  "dependsOn": []
}
```

Use the scene name and coordinates from the inspected identity. Add `"active": false` to disable the group.

For a part, use its own path and `child-object-v1`. Select its row and click **Copy ID** for its identity.

```json
"move-saw-mill-jetty": {
  "target": {
    "scene": "<scene from the inspected identity>",
    "path": "World/Large Scenery/Whittier/Whittier Saw Mill/Jetty",
    "component": "UnityEngine.Transform",
    "structure": "child-object-v1"
  },
  "placement": {
    "mode": "fixed",
    "position": [0.0, 0.0, 0.0],
    "rotation": [0.0, 0.0, 0.0, 1.0]
  },
  "dependsOn": []
}
```

A part's `placement` is relative to the group. It equals the part's map coordinates while the group is at its placement from the map. After you move the group, the **Placement** tab still shows map coordinates and Scene Patcher converts them when writing the file.

## What the patcher checks

A group edit needs a loaded scene and a path that identifies exactly one listed group. Scene Patcher checks for missing scripts and rigidbodies. If the path points to a group container such as `World/Large Scenery/Bryson/Bryson Yard`, edit the groups inside it. A failure leaves the file's other modifications eligible to apply.

Scene Patcher refuses to move or rotate a group or part if a renderer on it or below it is in a static batch. The game draws that renderer from a combined scene mesh, so it would stay at its old position. The refusal names the renderer, and **Disable** and **Enable** stay available.

A part edit needs a path that identifies one listed part of a group that passes the same checks. If the path points to the top scene object, such as a Bryson Yard lamp post, edit it as a group. The failure affects only that modification.

After a group edit, Scene Patcher checks the top object's placement and activity. Member parts must keep their relative placements, including parts with their own placements. Their activity follows their existing settings and any culler.

Each enabled culling sphere must stay with its culler and keep its radius. Separate parts still need culling when you disable a group. After a move, each enabled ground mask must register at its holder's new center and rotation. The edit fails if a mask doesn't follow.

After a part edit, Scene Patcher checks its placement and activity. The top object's and other parts' placements and activity must stay the same. Objects below the edited part keep their relative placements and the part's culler moves with it.

A game culler hides objects when its sphere leaves the camera's view. A moved or separate part outside that sphere can get a sphere of its own. Scene Patcher registers a sphere that encloses the part's renderers, colliders, and lights, so it can appear even when its group is out of view.

The original culler keeps its radius and covers the other parts. Objects between the original culler and the moved part stay on while either sphere is in view.

A moved part inside the original culler's sphere still uses that sphere. Moving a part back inside restores that coverage. An unmoved or disabled part gets no added sphere. Disabling a group pauses its parts' separate spheres.

When a part already has a culler, it moves with the part. Scene Patcher calculates separate spheres from the placement each time it applies the file.

Scene Patcher checks that a moved part outside the original sphere has its own sphere at the part.

If a check fails, Scene Patcher attempts to restore the group or part. If it can't verify restoration, it blocks edits to that object until **Recheck** succeeds or you reload.

## Limits

Terrain masks control grass and other ground detail. A native mask such as `br-house-track` at Bryson House Track stays at its original position. If you see grass through a moved group, move or add a mask in the native map editor. Scene Patcher moves [scene ground masks](#buildings-with-ground-masks) with their holders. Native masks in `Map.json` stay where the map places them.

In Railroader 0.6.3, after moving a group with a flattening mask, height measurements at the old and new positions returned to the earlier values after **Undo** and after **Remove modification**.

Scene Patcher tracks only the tile containing the mask's center. A depot mask is 10.2 m by 26.9 m with up to 16 m of falloff, enough to extend into a neighboring tile. **Retry** asks the game to rebuild the center tile. **Changes** can report completion while another tile still rebuilds. The same applies to location signs and road bridges.

If the game build doesn't let Scene Patcher read ground mask registration, group edits that need it are unavailable. The Hemingway marker can still move, leaving its mask behind.

On the base-game map the lake surfaces can move because the game draws them without static batching. A moved log pond carries its logs.

Soot decals stay in place when you move a road bridge. At Dillsboro Road Bridge 1, the soot disappears when the deck no longer covers the track.

Live checks are still needed for collision on moved road bridge decks and moved groups, crossing lights near a moved road bridge, collider bounds on moved rail bridges, culling on a Bryson Signs object, crossings with a moved neighbor, and multiplayer.
