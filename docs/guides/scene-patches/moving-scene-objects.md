<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable a group and its parts

Use the patcher to move, rotate, disable, or restore groups and their parts. These groups include platforms, lamps, signs, and small buildings that the native map editor does not edit. A part might be a sawmill jetty or a station lamp.

When you move a group, its members move with their colliders and culling spheres. Each part keeps its activity. When you edit a part, the change affects that part and the objects below it. The top scene object and the other parts stay in place.

The map's scene stores these groups. Props, masks, and other objects in the map's `Map.json` are native map data. Edit those in the native map editor. Editing a group requires patcher 0.5.0 or later. When you click **Save** in the native map editor, the patcher derives the dependency minimum from the scene patch file's content. See [the scene patch file reference](scene-patch-file-v1.md#dependency-minimum).

## Which groups are listed

In the outliner, each group appears once, under the group's category. See [selecting in the world](select-world-targets.md). A top scene object is a scene object directly below an object that only contains other groups under `World`, such as `World/Roads Barkers/1932 Chevy Truck LP`. Under `World/Large Scenery`, top scene objects are directly below a place's object that only contains other groups, such as `World/Large Scenery/Bryson/Bryson House Track`. An exception is `World/Large Scenery/Almond Bridge`, which is itself a top scene object because it contains the construction of one rail bridge. See [rail bridges outside Ela](#rail-bridges-outside-ela).

To be listed, a group must be saved in the scene, have a renderer, collider, light, storage pile, or log pond at or below its top scene object, and belong to no other family. The following objects have no group entry:

- Objects without a renderer, collider, light, storage pile, or log pond. A spawn point under `World/POIs` has its own **Spawn point** family; see [move player spawn points](moving-spawn-points.md).
- Visual effects, such as the fireflies under `World/Environment Effects`.
- Objects that only contain other groups, such as `World/Large Scenery/Bryson/Bryson Yard`. The patcher doesn't list them. Each of the 13 yard lamp posts below Bryson Yard is its own group.
- `Almond/Cube`, which has no model or game function.

A group contains only the objects saved below its top scene object in the scene. Moving it leaves nearby native map data in place. Edit Props, tanks, conveyors, and terrain masks from `Map.json` in the native map editor. For example, the coal and oil tanks beside the lamp post `Bryson Oil` and the conveyor beside the coal pile `Coal & Oil` at Andrews are Props, so they don't move with those groups.

Groups that contain game logic need separate support. They are marked `inspection only`, and the **Object** tab explains why. The same restriction applies to groups containing a station click spot or map icon. A group with a scene ground mask is listed; see [buildings with ground masks](#buildings-with-ground-masks) and [road bridges](#road-bridges).

Groups containing spawn points or a crossing pad are also marked `inspection only` and can't move as a whole. Edit their spawn points in the **Spawn point** family and the pad in the **Crossing pad marker** family. The **Placement** tab of a group that can't move as a whole, such as one that contains a station click spot or a construction controller outside a rail bridge, gives the reason and shows the group's position and rotation, without placement modes or actions. A group that contains track markers is listed; see [groups with track markers](#groups-with-track-markers). A group marked `inspection only` stays under its category in the outliner. A group that fits no category stands under **Unclassified**. These groups list no parts.

## Which parts are listed

Each group lists its parts below its own row, in alphabetical order. A part's row shows the path from the top scene object, such as `Jetty / Piece (2)`. A search matches the full name, including the group, such as `Whittier Saw Mill / Jetty / Piece (2)`.

A part is a scene object at any depth below the top scene object. Renderers and components aren't parts. To appear in the list, an object must be saved in the scene and have a renderer, collider, light, storage pile, or log pond at or below it. A saved object with a scene ground mask also appears, even without any of those. Parts can contain other parts, which move with them.

Some objects below a top scene object are not listed as parts:

- Sibling objects with the same name share one path. A scene patch file cannot tell them apart, so neither they nor the objects below them are listed.
- A level of a LOD group, such as `LOD0` and `LOD1` below a lamp, belongs to the entry of the object with the LOD group.
- An object that only carries a simple culler (the game's SimpleCuller), such as `Bryson House Track / Culled`, has no row of its own and appears in no world choice list. The parts in it are listed under their group, with the culler object in their name. A group whose top scene object carries the culler, such as Sylva Culled, keeps its group row and lists its models as parts. A modification whose path names such an object fails with the message "This path names an object that only carries a simple culler, which isn't an editable part. Edit its parts directly." The file's other modifications still apply.
- Objects the game moves during play, such as a clock hand at Bryson depot or the flame of a lantern, which the game turns toward the camera, are not listed as parts. Neither are the objects below them. These objects remain in their group and move with it.
- Objects without a renderer, collider, light, storage pile, or log pond, objects created while the game runs, and objects listed by another family have no part entry. The exception is an object with a scene ground mask, which is listed as a part.

## Move a group in the native map editor

Under each top scene object, the patcher finds the largest set of parts that are all within 373 meters of one another. If sets tie, it uses the first in the game's hierarchy order. Parts whose track binding sets their placement stay on the track and don't count toward the range. Other parts outside the set have their own outliner rows, and the **Object** tab identifies them as separate parts. A separate part stands under its group's category, whatever it would be on its own. It keeps its own kind only if its own category is the same as the group's; otherwise it takes the group's kind. For example, a dragged-out `Jetty` of the Whittier Saw Mill stays under the saw mill's category. A mod object duplicated from a separate part is listed under the same category and kind. Moving a part never changes the category or kind of its group.

If exactly one part lies in the set and the top scene object has no renderer, collider, light, storage pile, or log pond of its own, the patcher doesn't treat the top scene object as a group. Such geometry below the top scene object that isn't listed as a part also counts as its own, as the loader machinery of the `Coal Loader` at Robinson Gap Mine does, so that group stays. That holds whether the range split the other parts off or the game holds only that one part, as `Sylva Signs` holds only `Yard Limit Trackside`. It follows the map's placement and your own: dragging a part out of the range can dissolve its group. The outliner and **Select in world** don't offer it. Its part and the separate parts are listed side by side as objects of their own, under their own names and the group's category, as **Scene object** and without **Part of** or **Select group**, and you edit each one directly. The game still moves that part with the top scene object, so a modification of the group in the scene patch file still applies. The part left in the set shows that modification as changed and lists it on its **Changes** tab. **Remove modification** on that part removes the group's modification together with the part's own, and **Retry** on that tab retries terrain that the group's modification left pending. A group with no part left in the set keeps its row. A marker that follows its track doesn't count toward the range, but it still counts as a part of the group, so a group that keeps such a marker besides its one part in range keeps its row.

1. Open **Scene Patcher** and click **Refresh** in the command band. Search for the group, for example `Bryson House Track`, and select its row in the outliner. You can also use **Select in world** to select it by its marking, as described in [select world targets](select-world-targets.md). On the **Object** tab, **Identity** shows the component `UnityEngine.Transform` and the structure `scene-object-v1`. **Use in the game** identifies the group as decorative.
2. Click **Focus** in the command band to see the group.
3. On the **Placement** tab, change the six **Numeric** fields for position in map coordinates and rotation in degrees. Click **Apply** at the bottom of the tab. You can also use **Gizmo** or **Snap**, as for other objects, unless a ground mask refuses the move; see [buildings with ground masks](#buildings-with-ground-masks). See [using transform gizmos](using-transform-gizmos.md) and [snapping to track](snapping-to-track.md).

Moving the group moves its top scene object and its member parts. Separate parts stay in place. Save, Undo, Redo, and **Remove modification** in the footer work as described in [edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md). Removing the modification restores the placement from the loaded map and leaves any values other mods still set in effect.

If **Supported edits** on the **Object** tab lists the group's edits under **Unavailable:**, the reason on that line follows, for example a hierarchy path that two groups share.

## Disable or enable a group

Click **Disable** at the bottom of the **Object** tab to hide the group members and stop their colliders from colliding. Separate parts keep their activity. The game can still switch the top scene object and everything below it. Each part keeps its own **Enabled** setting, so clicking **Enable**, using Undo, or removing the modification restores the same group.

Disabling a group pauses the top scene object's simple culler if it has one and the group has no separate parts. Enabling the group resumes the culler.

## Move or disable a single part

1. Select the part's row in the outliner, for example `Bryson House Track / Ramp`. On the **Object** tab, **Identity** shows the component `UnityEngine.Transform` and the structure `child-object-v1`. **Use in the game** identifies the part as decorative.
2. On the **Placement** tab, change the **Numeric** fields and click **Apply**, or use **Gizmo**, **Snap**, or **Follow** as for other objects, unless a ground mask refuses the move. To switch the part off, click **Disable** at the bottom of the **Object** tab.

When you place a part within the group range of every other member, it belongs to the group. The footer tells you when it becomes a separate part or rejoins the group. If moving a part out leaves its group with one part, the group [dissolves](#move-a-group-in-the-native-map-editor). The outliner, **Part of**, **Select group**, and **Select in world** change once the edit is done, not while you drag the gizmo, and the selected part stays selected. Undo, Redo, and **Remove modification** of that move bring the group back or dissolve it again. Members keep their placement relative to the group when it moves. Separate parts keep their map placement. Saving records the membership, which applies across scene patch files regardless of key order or load order.

Click **Remove modification** to restore the part's unmodified placement and its membership based on the placements in the map. A member returns to its unmodified placement relative to its parent, which stays where it is. A part the map places outside the group returns to its unedited map placement.

**Disable** is unavailable for a part that a game culler switches on and off by camera distance; the editor shows the reason. The culler would override a stored disable, so the patcher cannot maintain it. A placement edit leaves the part in the state set by the culler.

## Groups with track markers

A group can contain track markers. Expand the group in either outliner view to see its signs. Each sign keeps its **Generic track marker** family and its own edits. From a sign's **Object** tab, click **Select group** beside **Part of** to inspect the whole group.

Select the group's row to [move or rotate its parts and fixed markers together](#move-a-group-in-the-native-map-editor). The signs in `Bryson Signs` and in `Signs` at Ela lie too far apart to form a group, and `Sylva Signs` holds a single sign, so each of these signs is listed and edited on its own. Select a sign's own row to move it individually. Each marker keeps its segment, end, and distance. To bind a marker to its new location, select it and set its binding. See [repair track bindings](repairing-track-bindings.md).

A marker or part that follows a track stays on its track point when the group moves or rotates, as a crossing pad does. The rest of the group moves around it. To make the marker or part move with the group again, select it and click **Stop** on the **Placement** tab's **Follow** mode, as described in [follow a track](following-track.md).

**Disable** and **Enable** are unavailable for such a group, and for a part that contains a track marker, with the reason `Disabling it would take its track markers off the track`. Disabling the group would take its markers off the track. A scene patch file that sets `active` for such a group fails with the message "This object contains track markers, so you can't enable or disable it. Disabling it would take its markers off the track." To switch a single marker off, disable it in the **Generic track marker** family.

The modification records only the group's placement. It records no track binding.

## Industry props and storage piles

You can move or disable an industry's decorative buildings and its storage piles to make room for extra track. The industry keeps working on its native track spans. In Railroader 0.6.3, Connelly still loaded on its original spans with a storage pile moved and with both its building and storage groups disabled.

- **Industry props** lists the decorative objects of industries, such as `Bryson Coal Dealer`, `Whittier Saw Mill Culled`, and `Mine 1` at Hewitt. **Loading docks** lists the low docks that stand at a track where cars load or unload, such as `Bryson House Track` and `Grain Elevator` at Andrews. On their **Object** tab, **Use in the game** says that the industry works on its native track spans, so moving or disabling the group or a part does not change loading or unloading.
- **Storage display** lists the storage piles of `Andrews Snowbird Paper`, `Sylva Paperboard`, and `Connelly` as groups. Each pile is a part of its group, such as `Connelly / Log Pile L1a` or `Andrews Snowbird Paper / Pulpwood Piles / Pile (3)`. Move a pile on its own, or move the whole group with all its piles.

On a pile's **Object** tab, **Use in the game** names the storage it shows, such as the industry's pulpwood storage. Moving or disabling the pile leaves that storage unchanged. The game links the pile to storage by ID, so it still fills and empties at its new position. Its logs, collider, and culling move with it. Disabling the pile hides it.

The industry itself is native map data. Its position, its track spans, and their delivery and loading points stay with the native map editor. The patcher does not move them, and moving a building or pile never moves a track span. To change where cars load and unload, edit the industry's track spans in the native map editor.

The `Coal Loader` at Robinson Gap Mine is a decorative group under **Industry props**, and you move or disable it like any other group. The game loads Robinson Gap coal by teleport between the industry's native track spans, not at the loader, so moving or disabling the loader doesn't change where loading happens. On its **Object** tab, **Use in the game** shows the same decorative text as the other decorative groups.

## Lake surfaces

You can move, rotate, or disable a lake surface to fit a changed river or track. A lake surface is a water mesh that the scene saves. `Fontana Lake (1)` and `Fontana Lake (2)` below `World/Rivers` are lake surfaces, each its own group under **Water**. The `Whittier Log Pond` group at the Whittier saw mill, under **Storage display**, contains a lake surface and a log pond.

Edit lake masks and rivers from `Map.json` in the native map editor. Native masks shape and color the terrain. The lake surface is a separate scene object, so moving it with the patcher leaves the native mask in place. To reshape the terrain under the moved water, edit the mask in the native map editor.

The `Whittier Log Pond` group has two parts: `Whittier Log Pond / Whittier Saw Mill Log Pond`, its lake surface, and `Whittier Log Pond / LogPond`, its log pond, which lays out the logs of the sawmill's storage in the water. Move the whole group to move the water with its logs, or move a part on its own.

On the **Object** tab of the `Whittier Log Pond` group and its `LogPond` part, **Use in the game** names the storage the log pond shows. It also explains that moving or disabling the group or log pond leaves the storage unchanged. The game links the log pond to storage by ID, independently of its position. After a move, the patcher moves the log pond's culling sphere and asks it to lay out its logs at the new position, as it does for a storage pile.

A Fontana lake is one object without parts. After a move, the patcher moves the sphere of its renderer culler to the lake's new place.

If the game draws a lake surface from a static batch, moving it would leave the water visible at its old position. The patcher refuses the move before changing anything and explains why. **Disable** and **Enable** still work. Under **Dependencies**, the lake surface's **Object** tab says whether its water is part of a static batch.

## Buildings with ground masks

A scene ground mask is a component that registers a shape in the game's terrain system where its object stands. The shape sets the ground and the vegetation there. The flag-stop stations `Alarka Jct Station`, `Cochran flagstopstation`, `Ela flagstopstation`, `Nantahala Station`, `Rhodo Station`, `Topton Station`, and `Wilmot Station`, and the depots `Alarka Depot`, `Almond Depot`, `Sylva Depot`, and `Southern Combination Depot` at Whittier, are groups under **Station building** with **Group** as their family.

In each of them, the mask is a `RectangleMapMask` on a part named `Mask`. The patcher lists `Mask` as a part because it has the ground mask, even though it has no renderer, collider, or light. On its **Object** tab, **Dependencies** explains that the mask flattens the ground and moves with this part, along with its effects on the terrain. The top scene object and any part above `Mask` name that part under **Dependencies** too, and their **Use in the game** says that the ground mask of the part `Mask` shapes the ground and the vegetation where it stands.

When a mask's holder moves, the patcher calls the game's `Rebuild` method to request one mask registration at the holder's center and rotation, followed by terrain and vegetation regeneration at the old and new positions. This behavior hasn't yet been observed in Railroader with a numeric height comparison.

As with a location sign, the patcher tracks the edited object's terrain output at the mask's center. Read the output under **Terrain** on the **Changes** tab. After an edit of the group, such as **Disable**, the **Terrain** line of `Mask` shows the group's result, for example `By the edit of its group Wilmot Station: Terrain updated: …`. Click **Retry** to request another attempt if a write stops. For a mask that crosses a terrain tile border, the patcher tracks and retries only the tile containing its center. See [the limits](#limits). Save doesn't write terrain output. If a write doesn't finish within 30 seconds, the patcher reports the completed and outstanding positions. See [move a location sign with its terrain effects](moving-location-signs.md#when-the-terrain-output-does-not-complete).

Moving a bridge, milepost, crossing pad, station map icon, or spawn point also moves any scene ground masks on that object or its children, including masks that flatten the ground. Its **Changes** tab shows the **Terrain** output. No such object has a mask on the Railroader 0.6.3 base-game map.

A part with its own placement moves its mask with it when its group moves, as it moves the part. Disabling a group or part is expected to release the mask through the component's lifecycle. Enabling it is expected to register the mask again. The patcher checks both transitions and fails the edit if the mask doesn't match the activity. This behavior hasn't yet been observed in Railroader. After **Undo**, **Redo**, restoration after a failed edit, and **Remove modification**, the patcher checks that the mask is back at its holder.

In Railroader 0.6.3, these buildings' masks also flatten the ground under them to a single height. Each mask moves with the object it is on, as other masks do. You can move the group, the `Mask` part, or a part above it with **Gizmo**, **Snap**, **Follow**, or **Numeric**. You can also enable or disable each object. The game builds each terrain tile from its base heights and the masks registered on it. After a move, it rebuilds the terrain at both positions. At the old position, it restores the ground height without the mask. At the new position, the mask flattens the ground. **Undo**, **Remove modification**, and restoration after a failed edit move the mask back and make the game rebuild the terrain at both positions again. When the world reloads, the game builds the terrain from the saved scene patch file, with the mask registered once at the object with the mask.

If the game's ground mask members are unavailable in a build, the group is refused with `The game's ground mask members are unavailable, so you can't move, enable, or disable this group or its parts.`

Hemingway flagstopstation isn't a group. The building's root has a marker of type Generic, so the object belongs to the **Generic track marker** family. Moving its marker also moves its ground mask, which flattens the ground, as with the station groups. On its **Object** tab, **Dependencies** names the object with the mask, because the **Generic track marker** family has no parts. Moving any other track marker object also moves the masks on that object or its children. This includes a mask on a `Loc:` location sign that moves with its parent. When you edit the location sign itself, the **Location sign** family moves its mask.

The game's progression switches the `Cochran flagstopstation`, `Alarka Depot`, and `Alarka Jct Station` groups and the track marker on `Hemingway flagstopstation` on and off when the map loads and whenever industries change. Without a disable, the game controls this activity. If you disable an object, it stays off even when progression would switch it on. The **Object** tab and footer's message area show an amber warning explaining that your disable keeps the object off despite progression.

**Enable**, **Clear activity**, Undo, or **Remove modification** returns the object to the state progression currently sets. If progression keeps an object off and you haven't disabled it, **Enabled** reads `Yes, but currently switched off by the game`. **Disable** is unavailable if the patcher can't maintain the disable because it can't share the object's activity with progression in this load or the game's progression members are unavailable. Its tooltip explains why. In Railroader 0.6.3, the disabled Cochran station group stayed off after the Alarka Branch progression milestone and after Save & Quit and reload. See [objects the game switches](scene-patch-file-v1.md#objects-the-game-switches).

## Buildings with lanterns and doors

Four buildings under **Trackside props** have objects that you click in the game:

- `Bryson Section House` has a trainman's lantern, `Bryson Section House / TrainmanLantern`, that switches on and off.
- `Bryson Tower Chance Clayton`, the tower at Bryson, has a lantern, `Bryson Tower Chance Clayton / Culling Container / TrainmanLantern`, and a name sign with its text on the part `Bryson Tower Chance Clayton / Culling Container / Sign-Station / Text`.
- `Bryson Turntable` and `Roundhouse 3` at Dillsboro are roundhouses. Each stall, such as `Bryson Turntable / Roundhouse / Stall (2)` or `Roundhouse 3 / Stall (1)`, has doors that open and close.

Move or disable these buildings and their parts as you would any other group or part. After a move, test the lantern or door by clicking it at its new position.

The game saves lantern and stall door states by key under the building's ID. Moving the object preserves those states. In Railroader 0.6.3, the Bryson Section House lantern could be switched at its new position, and the moved Bryson roundhouse doors could be opened. The lit and open states survived Save & Quit and reload. Disabling the state holder or an object above it stops the game tracking that ID. A save made while it is disabled might lose those states.

On the **Object** tab, **Use in the game** names the interactive objects and their keys for the group or part:

- A lantern reads `Lantern switch: click the lantern in the game to switch it on or off.`, followed by its key and the note that its state stays when the group or part moves.
- A stall reads `Door toggle: click the doors in the game to open or close them.`, with the same note.
- The object that keeps its toggles' states names their saved ID. For the tower, whose holder is an object that only carries a simple culler and has no row of its own, the group names it.
- The description of a group or part above the object that keeps its toggles' states, such as the `Bryson Turntable` group, warns that disabling the group or part also disables that object. Saving the game while that group or part is disabled might lose those states.
- If a group or part has interactive objects below it, its description gives the count.
- The tower's name text says that the scene keeps the text with the part, so the text moves with it.

The object that animates a stall's doors, such as `Stall (2) / Roundhouse Modular A Stall`, has no row of its own. It contains the stall's walls, roof, and doors and moves with its stall, so move the stall to move the doors. The turntable and the tracks into the stalls are native map data; move them in the native map editor.

## Rail bridges outside Ela

You can move, rotate, or disable a rail bridge outside Ela so that it stands where you moved its track in the native map editor. Each bridge is a group under **Bridge** > **Rail bridges**, beside `Ela Bridge`:

- `Bridge 1` at Bryson, with its parts `Bridge 1 / Abutments` and `Bridge 1 / Steel` and the objects below them.
- `Almond Bridge`, the top scene object at `World/Large Scenery/Almond Bridge`, with its parts `Almond Bridge / Abutments` and `Almond Bridge / Steel`. The top scene object carries the bridge's construction controller and culler, so the abutments and steel are parts of one group.
- `Plate Girder Bridge` at `World/Large Scenery/Plate Girder Bridge`, with five panels and two end sections as parts.

The bridge's colliders and culling move with it. After every edit, the patcher checks that each collider keeps its shape and enabled state. It checks that the physics bounds of box, sphere, and capsule colliders follow the bridge, but doesn't compare mesh collider bounds. It also verifies that nearby generated trestles remain unchanged. A bridge with a track component or generated trestle is refused.

Move the track in the native map editor. The track is native map data and keeps its trestle or steel flags. To make a rail bridge or one of its parts move with the track, place it under the rails and use [**Follow**](following-track.md). If you use **Snap**, check the bridge's alignment under the rails. Adjust its placement by hand if needed before starting **Follow**. The bridge keeps its position and rotation relative to the selected track. For fixed placement, use the following steps.

1. In the native map editor, move the track that the bridge carries.
1. In **Scene Patcher**, select the bridge under **Bridge** > **Rail bridges** in the outliner and move it onto the moved track, as described in [move a group in the native map editor](#move-a-group-in-the-native-map-editor). To move only the steel or the abutments, select that part instead.
1. Click **Save** in the native map editor.

### Construction segments

Bryson Bridge 1 and the Almond Bridge are rail bridge constructions. Each has a construction controller. On the **Object** tab of the construction and its parts, **Use in the game** names the construction segments. The controller reads their construction state by ID. In Railroader 0.6.3, changing the construction state of a replacement segment at Bryson Bridge 1 hid and restored its bridge parts. A plate girder bridge has no construction controller, and its **Use in the game** reads as decorative.

The **Connections** tab lists each construction segment under **Observed bindings**, such as `Construction segment: <segment ID>`. If you split or replace the track natively, a segment can stop existing. The tab then shows its ID followed by `no longer exists`, and the construction's top scene object shows it as a problem, marked **!** in the outliner. In Railroader, a deleted construction segment of `Bridge 1` at Bryson left the bridge's parts visible and made the game report an error when the world loaded. The problem names the segment. Click **Repair construction segments** under **Detected problems** to open the **Connections** tab, and see [repair the construction segments of a rail bridge](repairing-construction-segments.md). The problem disappears after the repair.

### Disable an object that the construction switches

You can disable a rail bridge's top scene object or a part. If a construction controller would switch it on, it stays disabled and the **Object** tab and footer show an amber warning. For an object the controller switches, **Enable** or **Clear activity** returns it to the state the controller currently sets. In Railroader 0.6.3, disabled steel on Almond Bridge stayed off when its segment reached Complete.

A part moved outside its culler's sphere gets its own culling sphere, as described in [what the patcher checks](#what-the-patcher-checks). For a part that the controller switches, its own sphere shows the part only while the controller shows it.

## Road bridges

You can move, rotate or disable a road bridge so that it stands where you moved its road in the native map editor. Each road bridge is a group under **Bridge** > **Road bridges**, with its deck, abutments, and other objects as parts:

- `Almond Road Bridge` and `Whittier Haywood Road Bridge` below `World/Large Scenery`.
- `Concrete Road Bridge - 20m` below `World/Roads Bryson`, and `Concrete Road Bridge - 60m` under the `World/Roads Bryson/US19 Gov Island` object.
- `Dillsboro Haywood Road Bridge`, `Dillsboro Road Bridge 1`, `Dillsboro Road Bridge 2`, and `Old Home Town Road Bridge` below `World/Roads Dillsboro`.
- `Sylva Road Bridge`, `Sylva Road Bridge 20m`, and `Sylva Road Bridge 20m (1)` below `World/Roads Sylva`.
- `Concrete Road Bridge - 20m` and `Whittier Road Bridge` below `World/Roads Whittier`.
- `Wilmot Road Bridge` below `World/Roads Wilmot`.

The road is native map data. The **Placement** tab offers fixed placement and **Follow** for a road bridge and its parts, as for other groups. Move the road before moving the bridge onto it.

1. In the native map editor, move the road that the bridge carries.
1. In **Scene Patcher**, select the bridge under **Bridge** > **Road bridges** in the outliner and move it onto the moved road, as described in [move a group in the native map editor](#move-a-group-in-the-native-map-editor). To move only one object of the bridge, select that part instead.
1. Click **Save** in the native map editor.

The bridge moves with its colliders and its culling. Each road bridge carries a renderer culler on its top scene object; the patcher moves the culler's sphere to the bridge and keeps its radius. After every edit, the patcher checks that each collider keeps its shape and enabled state, and that the physics bounds of each box, sphere, or capsule collider follow the bridge.

A road bridge can have a scene ground mask, a `RectangleMapMask` on its top scene object that extends the length of the bridge. In Railroader 0.6.3, the scene configures it as a tree-cutting mask, so it is expected to keep trees off the bridge. On the bridge's **Object** tab, **Dependencies** identifies the top scene object as the mask's holder. **Use in the game** describes the bridge as decorative, identifies its road as native map data, and explains the mask's effect.

When the bridge moves, the patcher asks the game to rebuild the mask with one registration at the bridge's center and rotation. It tracks terrain output at the old and new positions, as described in [buildings with ground masks](#buildings-with-ground-masks). Read the output under **Terrain** on the **Changes** tab and click **Retry** to request another attempt if a write stops. Moving a part leaves the mask on the top scene object in place. Disabling the bridge releases the mask, and enabling it registers the mask again. See [the tested road bridge behavior](#limits).

Two bridges differ:

- The mask of `Old Home Town Road Bridge` also flattens the ground. It moves with the bridge, and the game rebuilds the terrain at both positions, as with the station buildings.
- The mask component of `Whittier Road Bridge` is disabled in the scene. It has no registration, so the bridge moves without a rebuild and without terrain output. Its **Dependencies** name no ground mask, **Use in the game** names no terrain, and the **Changes** tab shows no **Terrain** section for it.

The 60-meter bridge at US19 Gov Island is separate from the grade-crossing setup beside it. Both are under `World/Roads Bryson/US19 Gov Island`. When you move the bridge, the crossing, its masts, and its bell stay where they are. See [move existing crossing equipment](moving-crossing-equipment.md).

Two smoke decals at Dillsboro, `World/Roads Dillsboro/Bridge Smoke Decal Projector` and `Bridge Smoke Decal Projector (1)`, stand 9 m from the top scene object of `Dillsboro Road Bridge 1` and 4 m from the top scene object of `Old Home Town Road Bridge`, and are expected to darken those bridges above the track. They are scene objects of their own beside the bridges, not parts of them, and the patcher does not list them because a decal projector has no renderer, collider, or light. The decal keeps its position. At Dillsboro Road Bridge 1, the soot stopped appearing after the bridge moved and returned on Undo.

## Crossbucks at unprotected crossings

You can move, rotate or disable a crossbuck at an unprotected crossing so that it stands beside the road where you moved the road or track in the native map editor. Each crossbuck is its own group under **Grade crossing**, wherever its crossing stands below `World`, such as `World/Roads Andrews/Crossing Unprotected - Robbinsville/Sign-Crossing0 (1)`. In the outliner, its row reads `Sign-Crossing0 (1)` and stands under the row of its crossing, for example `Crossing Unprotected - Bryson Everett`, with the crossing's pads. Crossings of one name stand under different places, such as `Crossing Unprotected - Robbinsville` under Andrews and under Topton. To find a crossing's crossbucks, search the outliner for the crossing's name. The row's tooltip shows the full path. A crossbuck is one entry: its model and LOD levels have no rows of their own.

A crossbuck uses fixed placement or **Follow**, and **Enabled**. Move it as described in [move a group in the native map editor](#move-a-group-in-the-native-map-editor), and disable it as described in [disable or enable a group](#disable-or-enable-a-group). Only the crossbuck changes. The crossing pad, the whistle signs, and the other crossbuck of the crossing keep their own families and stay where they are. To rebind the pad, see [rebind crossing pads](rebinding-crossing-pads.md); to move a whistle sign, see [repair track bindings](repairing-track-bindings.md).

Each crossbuck carries a renderer culler on its top scene object. The patcher moves the culler's sphere to the crossbuck and keeps its radius. Disabling the crossbuck releases its sphere, and enabling it registers the sphere again.

On the **Object** tab, **Use in the game** says that the crossbuck is decorative: the game reads nothing from it. The auto engineer sounds the horn at the crossing's pad marker, which stays in place, so moving or disabling a crossbuck changes no game function.

### Crossings that share one path

The three unprotected crossings below `World/Roads Bryson/Old River Rd` have the same name, `Crossing Unprotected`, so their crossbucks share one hierarchy path. The patcher tells them apart by the marker ID of each crossing's pad, `Mbkd`, `M0sh`, or `Mgdu`. The target keeps the hierarchy path and names the ID in its own member, `padMarkerId`:

```json
"target": {
  "scene": "<scene from the inspected identity>",
  "path": "World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)",
  "component": "UnityEngine.Transform",
  "structure": "scene-object-v1",
  "padMarkerId": "Mbkd"
}
```

In the outliner, each of the three crossings is its own `Crossing Unprotected` row with its two crossbucks and its pad. The inspector's title shows the ID in the crossbuck's name, for example `Sign-Crossing0 (1) at Crossing Unprotected in Old River Rd (pad marker Mbkd)`. On the **Object** tab, **Identity** shows it as **Pad marker ID** below the path. **Copy ID** copies it as `padMarkerId` beside the path. Without `padMarkerId`, the path names all three crossbuck, so the modification fails before anything changes. If `padMarkerId` matches no crossing pad at that path, it identifies no crossbuck and the modification also fails. When a crossing has a unique name, its crossbuck's path alone identifies it and the target refuses `padMarkerId`. Targets that aren't crossbucks also refuse this member.

### Move a crossing as a whole

A crossing without signals has no controller, so you move it from its own row in the outliner. Selecting that row inspects the crossing object, which contains the crossbucks and pads. Its crossbucks move together and keep their placement relative to each other, a crossbuck with its own placement included. Its crossing pads stay where they are with their track bindings. This works for a map crossing, a duplicated crossing, and crossings that share a path.

1. Select the crossing's row in the outliner. The outliner lists its crossbucks and pads under that row. The **Object** tab reads **Move or rotate the whole crossing. Its crossbucks move together, and its crossing pads stay in place.**
1. On the **Placement** tab, move or rotate the crossing as you would a group, with **Numeric**, **Gizmo**, or **Snap**, or make it follow a track with **Follow**. See [move a group in the native map editor](#move-a-group-in-the-native-map-editor). The **Placement** tab and the gizmo use the middle of the parts that move together, without the pads, while the crossing's object frame and square marker enclose every part the outliner lists, pads included. See [what an object frame includes](select-world-targets.md#what-an-object-frame-includes).
1. **Enable** and **Disable** are unavailable for the crossing as a whole, with the reason `Disabling it would take its crossing pads off the track`. Enable or disable each crossbuck on its own instead.

To move one crossbuck on its own, select its row and move it as described in [move a group in the native map editor](#move-a-group-in-the-native-map-editor). Each crossbuck is still moved, rotated, enabled and disabled on its own.

A duplicated crossing moves the same way. Its placement is where the patcher builds it, and a later move puts it at the new place. In the scene patch file, the crossing object's target uses the structure `crossing-object-v1`; see [crossing without signals](scene-patch-file-v1.md#crossing-without-signals).

## Write the modification by hand

Click **Copy ID** in the command band to copy the identity. Add a modification under a key of your choice in the `modifications` object of `Data/scene-patches.json`, as described in [scene patch file v1](scene-patch-file-v1.md):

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

A part modification uses the part's path and the structure `child-object-v1`. Select the part's row and click **Copy ID** to copy its identity:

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

The part's `placement` is recorded relative to the group. While the group stands at its map placement, the recorded values equal the part's map coordinates. After the group moves, the recorded values differ from the map coordinates that the **Placement** tab shows. The patcher converts between them when it writes the file.

## What the patcher checks

Before changing a group, the patcher checks that its scene is loaded, its path names exactly one listed top scene object, and it contains no missing script or rigidbody. If the path names an object that only contains other groups, such as `World/Large Scenery/Bryson/Bryson Yard`, the modification fails with the message "This path names an object that only contains other groups, which isn't a group itself. Edit the groups inside it." A modification also fails if its path names no group or several groups. In each case, the file's other modifications still apply.

For a part, the path must name exactly one listed part, and its group must pass the same checks. If a part modification names a top scene object, such as a yard lamp post below Bryson Yard, it fails with an explanation that the path names a group and not a part. The file's other modifications still apply. Edit that object as a group.

After changing a group, the patcher checks that the top scene object's placement and activity match the mod values. Parts must keep their placement relative to the top scene object, including those with their own placement. Each part must keep its activity unless a culler switches it.

The sphere of each enabled culler must stay at the culler and keep its radius from the scene. When you disable a group with separate parts, culling stays active for those parts. After a move, each enabled ground mask must register at its holder's new center and direction. If a mask doesn't follow its holder, the edit fails.

After changing a part, the patcher checks its placement and activity. The top scene object and every other part must keep their placement and activity. Objects below the edited part must keep their placement relative to it. A culler on a moved part moves with it.

A game culler hides its objects when its sphere leaves the camera's view. A moved or separate part outside an ancestor culler's sphere can get a sphere of its own. The patcher centers the sphere on the bounds of the part's renderers, colliders, and lights, sizes it to enclose them, and registers it with the game's culling manager. The part can then appear whenever its own sphere is in view, regardless of how far it is from its group.

The original culler keeps the radius set in the scene, and the group's other parts continue to use its sphere. Objects between that culler and the moved part stay on while either sphere is in view.

A part you move within the culler's sphere gets no sphere of its own. Neither does a part you have never moved. Moving a part back inside the original sphere returns it to that culler. A disabled part has no sphere of its own. Disabling a group pauses its parts' separate spheres.

A part with its own culler keeps that culler, which moves with the part. The scene patch file has no fields for these culling changes. The patcher derives the separate spheres from the placements each time it applies them.

After changing a part, the patcher also checks that every moved part outside a culler's sphere has a separate sphere at the part.

If any check finds a difference, the modification fails and the patcher restores the group or part. If it can't verify restoration, it reports incomplete cleanup and blocks further edits to that group or part until **Recheck** succeeds or the world reloads.

## Limits

Grass and other terrain detail under a group come from the terrain and its masks. A native map mask, such as `br-house-track` under Bryson House Track, keeps the ground clear at the group's original position. After a move, grass grows through the group at its new position until you move or add the mask in the native map editor. A scene ground mask is different: the scene saves it, and the patcher moves it with its holder, as described in [buildings with ground masks](#buildings-with-ground-masks). Native masks in `Map.json` stay where they are.

In Railroader 0.6.3, terrain heights were measured after moving a group with a flattening ground mask. After both **Undo** and **Remove modification**, the ground at the old and new positions returned exactly to its earlier height.

A mask whose shape crosses a terrain tile border is tracked only on the tile of its center. A depot mask is 10.2 m by 26.9 m, with up to 16 m of falloff, so its footprint can cross such a border. **Retry** asks the game again only for the tile of the center, and the terrain output on any other tile of the shape is not tracked. Location signs and road bridges behave the same way, so **Changes** can report completion while a neighboring tile is still rebuilding.

Without the game's ground mask members, the groups with a mask are refused, but the Hemingway marker is not refused and would move without its mask. This is a limit of this version.

You can move each lake surface on the base-game map because the game draws none of them from a static batch. The logs of a moved log pond follow it.

The patcher cannot move the soot decals under a road bridge. At Dillsboro Road Bridge 1, the soot disappears when no bridge stands above the track.

These behaviors haven't been verified in Railroader: collision on a moved road bridge deck or at a moved group's new place, the crossing lights near a moved road bridge, the collider bounds of a moved rail bridge, a Bryson Signs object whose own culler runs, a grade crossing with a moved neighbor, and multiplayer.
