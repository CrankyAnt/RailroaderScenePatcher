<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader Scene Patcher

This context covers scene patches supplied by mods and made through scene patch editing.

## Language

### Railroader terminology

These terms retain the meanings in Railroader's [asset-pack guide](https://docs.railroadergame.com/modding/asset-packs/), [map-modding guide](https://docs.railroadergame.com/modding/map-modding/) and [load-order reference](https://docs.railroadergame.com/modding/load-order/).

**Mod**:
An addition to Railroader that a player enables for a new game or an existing save. The **map-adding mod** that supplies a save's **map** must stay enabled for that save.
_Avoid_: Asset pack, MapMod

**Map definition**:
The game's identified definition of a map, which is either selectable or a **map patch** (see **Map patch**). A definition and the **mod** that contains it are distinct.

**Map patch**:
A **map definition** that the game marks as a map patch, which changes its **patch target** inside a save and holds only the differences from it. It applies while its **mod** is enabled, on a save of its **patch target** or of a **map** that has the **patch target** among its **map layers**, and is not selectable.
_Avoid_: Patch, patch map

**Patch target**:
The map a **map patch** changes, the last entry of its **map layers**, which must be a map and not another **map patch**; the game's docs also call it the target or target map. A **scene patch file**'s **scene target map** can differ, for example the **bottom map layer** when the patch target is a **layered map**.

**Map layer**:
A **map definition** referenced by another **map definition** as inherited map content, which is source context and not another active edit target. A **map patch** names its **patch target** and any **map patches** it builds on in its map layers.
_Avoid_: Native map layer

**Bottom map layer**:
The lowest of all layers that the game composes for a **map definition**, including the layers of its **map layers**. A **map definition** without **map layers** is its own bottom map layer; a **map patch**'s is the bottom map layer of its **patch target**.

**Terrain tile set**:
A named set of terrain tiles that forms a map's ground. A **map definition** that is not a **map patch** names every set it needs, including those of its **map layers**, and can use a set that another **map definition** brings.
_Avoid_: Tile set, terrain source

**Map**:
The **map definition** a player chooses for a new game and the save retains. Where "map" does not mean a save's map, it is the ordinary word.

**Base-game map**:
The **map definition** Railroader supplies with its own **terrain tile set**, listed as Railroader Base Map in New Game.
_Avoid_: Base map, base layer

**Layered map**:
A selectable **map definition** that builds on other **map definitions** through its **map layers**. Terrain does not inherit through **map layers**, so a layered map must list every **terrain tile set** it needs, including those of its **map layers**.
_Avoid_: Map edit

**Whole new map**:
A **map definition** that has no **map layers** and supplies its own **terrain tile set**.
_Avoid_: Total conversion

**Map-adding mod**:
A **mod** that supplies a selectable **map definition**. A **mod** with only a **map patch** is map-changing, not map-adding.

**Map-changing mod**:
A **mod** whose content applies to a **map** it does not supply, such as the **base-game map**, through a **map patch**, a **map-changing script** or a **scene patch file**. A **mod** can be both map-changing and map-adding.

**Map-changing script**:
A **mod**'s script that changes map data as the game loads it outside the **native map editor**.
_Avoid_: Merge script

**Scene target map**:
The **map definition** that a **scene patch file** names. A **scene patch file** that names a **map patch** is skipped in play.
_Avoid_: Target map, target when it means a map

**Native map editor**:
The game's own map editor. It edits **native map data**, and only a **map definition** of the **mod** being developed.

**DLL mod**:
A **mod** that adds code to the game itself rather than map content. The Scene Patcher is a DLL mod.
_Avoid_: Script mod

**Load order**:
The order in which Railroader loads enabled **mods**. For **map patches**, the game also orders the **map patches** a **map patch** lists above its **patch target**; load order decides where no listing does.
_Avoid_: Native pack load order

### Unity terminology

Unity scene retains its meaning in Unity's [scene documentation](https://docs.unity3d.com/6000.0/Documentation/Manual/CreatingScenes.html).

**Unity scene**:
A Unity container for **scene objects**, including their hierarchy and components. A Unity scene is distinct from Railroader's **map definition** and **map layers**.
_Avoid_: Source scene

### Patcher terminology

These are project terms for editing and applying scene patches, not additional Railroader definition types or Unity object types.

**Scene object**:
An object in a **Unity scene** loaded for the map that may have **physical placement**, activity, **logical bindings** or dependent state. A top scene object heads a **complex**, and a **child object** below it can have its own placement or activity.

**Mod object**:
An **added object** that a **mod** created with Duplicate from a supported **scene object** and rebuilds at each load from a source in the scene; its identity, placement and state are its own, and its **category** and **kind** are its source's. Unlike a **modded object**, it is not an **existing target**.
_Avoid_: Copy, duplicate (for the object), user object

**Location sign**:
A board **scene object** whose **physical placement** is independent of any **logical binding** to a track. The scene names these signs with "Loc:".

**Terrain output**:
Content generated for terrain tiles from the current scene state, including vegetation affected by a **location sign**.

**Scene patch**:
Desired changes that a **supplying mod** makes to supported **scene objects** and their **relationships**.
_Avoid_: Patch, patch history, movement script

**Scene patch file**:
The file in a **mod** that expresses the **mod**'s **scene patch**. It is not the map data file of a **map patch**.
_Avoid_: Patch, patch document, scene-patch document, patch history

**Equal content**:
Two **scene patch file** texts have equal content when they say the same thing: the order of keys and members, spacing, comments, the written form of a number and the order of a **modification**'s dependencies do not count.

**Saved**:
The state of a **scene patch file** whose current content and the text last read or written have **equal content**. A **scene patch file** that did not exist at load is Saved while it has no **modification**.
_Avoid_: Clean, unchanged on disk

**Canonical order**:
The fixed order of keys and members that a Save produces when it writes a **scene patch file**. Reading a **scene patch file** never changes its order.

**Protected scene patch file**:
A **scene patch file** that **scene patch editing** will not overwrite: one that is unreadable, in a format this version does not understand, for another map, unsafe to convert, or changed outside **scene patch editing** since it was read. Protection ends when the modder corrects the file outside **scene patch editing**, replaces it with a **fresh start** or, for a file that changed since it was read, chooses the file version, keeps the editor version or imports changes from the file.

**Fresh start**:
Replacing a **protected scene patch file** with a new **scene patch file** for the **edited mod**, only after explicit confirmation and a backup of the original.

**Mod value**:
A value that a **supplying mod**'s **scene patch file** sets for a **scene object**. Where the **mod** sets no value for an **existing target**, that target retains its **effective underlying state**.
_Avoid_: MapMod value, authored value, authored state, authored binding, authored activity

**Physical placement**:
A **scene object**'s position and rotation in the map.
_Avoid_: Binding

**Logical binding**:
A **relationship** from a **scene object** to another object or track whose meaning is defined by the game.
_Avoid_: Placement

**Broken binding**:
A **logical binding** whose stored reference isn't in the loaded map, such as a missing segment or a distance beyond the end of its segment. It is distinct from a valid but incorrect **logical binding**.

**Following placement**:
**Physical placement** defined relative to a **follow anchor**, so that the **scene object** moves with it.
_Avoid_: Track-following placement, track following, object following

**Follow anchor**:
The **track location** or track node that a **following placement** is defined relative to. A follow anchor is part of **physical placement** and is distinct from a **logical binding**.
_Avoid_: Target, follow target, binding, parent, host

**Last place**:
The map position and rotation, stored with a **following placement**, at which the **scene object** stands while its **follow anchor** isn't on the track. It is distinct from a **place**, which the game names.
_Avoid_: Fallback position, cached place

**Existing target**:
A supported **scene object** that already exists in the **map context** and is identified for a **scene patch**.

**Modded object**:
An **existing target** that a **supplying mod** changes through a **modification** in its **scene patch file**.
_Avoid_: Authored object

**Supported operation**:
A scene change that the patcher can edit and apply for an applicable **scene object** and **relationship**.

**Coherent operation**:
A single user-recognizable scene change with one outcome and one restoration boundary.

**Registration**:
An object's membership in a game system that makes the object available to that system, such as a **scene marker** listed at a **named location**.

**Added object**:
A **scene object** that a **mod**'s **scene patch** adds, rather than a **scene object** already in the **map context**. Native objects that are new to a particular **mod** are not automatically added objects.
_Avoid_: Authored addition

**Existing crossing**:
A protected road crossing already present in the map.
_Avoid_: New standalone crossing

**Map context**:
The context against which a **scene patch**'s targets, tracks included, are identified: in the **native map editor**, the edited **map definition** and its **map layers**. In a save, the map IDs in play are the loaded **map** and its **map layers**, and an applied **map patch**'s ID is not one of them.

**Supplying mod**:
The **mod** that owns a **scene patch file**, regardless of which **map definition** or **mod** contains an **existing target**.
_Avoid_: Supplying MapMod, target owner

**Edited mod**:
The **supplying mod** that owns the **map definition** open in the **native map editor**, whether selectable or a **map patch**. Supplying **map layers** or **terrain tile sets** alone does not make another **mod** the edited mod.
_Avoid_: Active edited MapMod

**Underlying mod**:
A **supplying mod**, other than the **edited mod**, that owns a **map layer** of the edited **map definition**, at any depth.

**Managed object**:
A **scene object** that RR Editor Tools, another mod for the **native map editor**, removed, or whose place comes from an edit by RR Editor Tools instead of from the map or a **scene patch**. The patcher can't edit it until RR Editor Tools restores it or the patcher **takes it over**.
_Avoid_: Blocked object, locked object

**Take over**:
To replace the RR Editor Tools edit or removal of a **managed object** with a **modification** of the **edited mod**, at the modder's request. The modification gives a moved object the same place and disables a removed object.
_Avoid_: Convert, import, adopt

**Load attempt**:
One pass in which a player's game applies its **scene patches** to the loaded world. Loading the same **map** again starts a new load attempt, which checks each **modded object** and **added object** again by its identity.

**Retained world**:
A loaded **map** whose **scene objects** a later **load attempt** in the same **map context** may find kept or rebuilt. A kept object keeps its state; a rebuilt object receives its **modification** as new.

**Effective underlying state**:
The state that remains for an **existing target** or another **supplying mod**'s **mod object** without a particular **modification** by its **supplying mod**, including the applicable native context and other retained **modifications** in that editing or runtime context.

**Unpatched state**:
A **scene object** as the map holds it before any **scene patch** applies, with no **modification** of any **supplying mod**. Its **category** and **kind** come from this state, so no edit changes them; a **mod object** takes both from its source.
_Avoid_: Unpatched traits, original state

**Informational overlap notice**:
A notice during play that a **mod value** of an **existing target** isn't used, because a **supplying mod** that loads later, and that doesn't require the first one, sets it differently. It indicates possible incompatibility, not a proven conflict.

**Format version**:
The version that identifies the meaning of the data in a **scene patch file**. It is separate from the release versions of the patcher and **supplying mod**.

**Checked build**:
A Railroader build for which the patcher's relevant game functions and prerequisites have been explicitly checked.

**Track group**:
A named set of track that the map enables or makes available as a whole, for example through **map features**.

**Progression**:
The game's unlocking of stations and industries as play advances. A progression controller switches the **scene objects** of a station on or off from the station's progression state.

**Milestone**:
A step in the game's **progression** that the player starts and that the game completes, such as building a branch, reopening existing track or installing a diesel fueling stand.

**Construction milestone**:
A **milestone** that lays out one or more **track groups** and completes when every segment in them is built.

**Activation milestone**:
A **milestone** that reopens existing track and completes as soon as the player starts it.

**Delivery milestone**:
A **milestone** that completes when the player has delivered its goods, after which the game unlocks its **map features**.

**Build phase**:
A step in the construction of a track segment, such as abutments, ties or rails. The kind of segment determines its build phases, so segments of one **construction milestone** can have different ones.
_Avoid_: Construction phase, stage

**Milestone moment**:
A point in the course of one **milestone** that a player reaches: it starts, one of its track segments finishes a **build phase**, or it is completed. An **activation milestone** has only its completion.
_Avoid_: Milestone phase, stage

**Required milestone**:
A **milestone** without which the player can't start another one, because the game lists it as a prerequisite or because only its track connects the other one to an interchange.
_Avoid_: Dependency

**Milestone link**:
The connection, made in a **scene patch file**, of a **scene object** or a native object to the **milestone moment** at which it appears, the one at which it disappears, or both. It is distinct from a **following placement**, which sets where a **scene object** stands. The window calls a native object a Map Editor object.

**Removed mark**:
The statement in a **scene patch file** that a native object, which a **delivery milestone** unlocks, is absent from the **mod**'s map on purpose.

**Completed mark**:
The statement in a **scene patch file** that a **milestone** counts as completed for players, who then don't pay for it or build it.
_Avoid_: Disabled milestone, skipped milestone

**Mod feature**:
A part of a **mod** that applies only while a setting in Railroader Mod Settings is on, or while track from another **mod** is present. Each option of a setting with several choices is a mod feature of its own, and a **map feature** belongs to the game instead.
_Avoid_: Optional part, feature (alone), phase, key, option

**Feature combination**:
Two or more **mod features** taken together, which applies while all of them are on. Its **variant** then replaces the **variants** of those **mod features**.
_Avoid_: Link, link file

**Base mod**:
Everything in a **mod** that doesn't belong to a **mod feature**. The window calls it Default (base mod).
_Avoid_: Base, base map

**Variant**:
The **mod values** that a **scene patch file** sets for one object for the **base mod**, for a **feature combination**, or for one or more **mod features**, any of which is enough. The **base mod**'s variant applies while none of the object's other variants does; where no variant applies, an **existing target** keeps its **effective underlying state** and a **mod object** is absent. The window and the Wiki call it a version.
_Avoid_: Version (elsewhere), state, phase

**Feature instance**:
An extra instance of an object that the patcher makes at load when the **mod features** that are on put the object at more than one place. Unlike a **mod object**, it isn't in the **scene patch file** and has no row in the **outliner**.
_Avoid_: Copy, duplicate

**Map feature**:
A part of the map that the game unlocks as a whole, such as a branch, a facility or a signal system, switching on the tracks and **scene objects** it names.

**Group-driven activity**:
A **scene object**'s activity as the game sets it from whether its **track group** is enabled, or as the game's **progression** or a **map feature** switches that object.
_Avoid_: Group-following object

**Group subscription**:
A **scene object**'s dependence on its **track group**, through which enabling or disabling the group changes the **scene object**'s activity.

**Explicit disable**:
A **mod value** that holds a **scene object** inactive, which takes precedence over later activity that the game sets from track enablement.

**Circuit**:
One detection unit of an **existing crossing**'s controller: an **island span** between approach A and approach B along one **circuit route**. Its two approaches are interchangeable, and a crossing over two tracks needs a circuit for each track.

**Circuit route**:
The continuous track along which a **circuit**'s **detection spans** lie, from the far end of approach A through the **island span** to the far end of approach B.
_Avoid_: Route, routed spans

**Detection span**:
A crossing's **track span** in the scene that a **circuit** uses to detect trains. **Approach spans** and **island spans** are detection spans, either the map's own or **owned spans**.

**Island span**:
The **detection span** of a **circuit** at the road, covering the road with a short margin on each side. While any car overlaps it, the crossing keeps its lights on, its bell ringing and its gates down.

**Approach span**:
A **detection span** of a **circuit** that runs from the **island span** away from the crossing along the **circuit route**. A car on it that would reach the crossing within the **warning time** starts the crossing's warning.

**Warning time**:
The time before a train reaches a crossing at which its controller acts: at the lights warning time it turns on the lights and bell, and at the shorter gates warning time it lowers the gates. Each crossing controller stores its own.

**Line speed**:
The speed the patcher assumes for a train on an **approach span**: the lowest track speed limit along it, or the game's default railroad speed limit where a track sets none.

**Crossing coverage**:
The tracks each **circuit** of an **existing crossing** detects, which a **supplying mod** sets per **circuit** as omitted, selected tracks or detached. The tracks are picked through a **circuit route**, never by proximity.

**Owned span**:
A **detection span** that a **supplying mod**'s **coherent operation** constructs and registers for selected tracks. Removal and cleanup remove owned spans; the map's own **detection spans** are never removed.

**Detection addition**:
A **circuit** that a **supplying mod** adds to an **existing crossing** along a chosen **circuit route**, with an identity local to that **mod**. It leaves the native **circuits** intact and does not count as an **added object**.
_Avoid_: Authored addition

**Modification**:
An entry in a **scene patch file**, identified by its modification ID, that holds the **mod values** a **supplying mod** sets for one **existing target**, one **mod object** or one **child object** of a **mod object**.

**Format version**:
The number in a **scene patch file** that states which file format it follows. It is distinct from the minimum patcher version in a **patcher dependency**, which rises when a **mod** uses a newer function of the patcher.
_Avoid_: File version

**Patcher dependency**:
A **supplying mod**'s declared dependency on the patcher, with the minimum patcher version that the **mod** requires.

**Fixed placement**:
A **physical placement** independent of a **follow anchor**, expressed in map coordinates for a top **scene object** or **separate child object**. For a **child object** within a **complex**, it gives the child's position and rotation at the top object's map placement and preserves their relative placement as they move.

**Owned state**:
State that a **supplying mod**'s **coherent operation** constructs or registers, such as an **owned span** or an **added object**. Cleanup removes only owned state.

**Refusal**:
An edit or a **modification** that the patcher refuses before it changes anything, with the reason stated. Nothing needs restoring after a refusal.
_Avoid_: Rejection

**Real risk**:
A consequence that alone lets the patcher refuse an edit: a crash or exception, an unsavable or irreparable state, including a state the **scene patch file** would keep but the game does not, or a game error the patcher cannot catch. An edit without one, even one with no effect, is the modder's choice.

**Restored failure**:
An edit that failed after it began to change the scene, and whose captured prior state the patcher restored and verified. It is distinct from a **refusal** and from **incomplete cleanup**.

**Incomplete cleanup**:
A failed edit whose restoration the patcher could not verify, which blocks further edits of the object until a **recheck** confirms agreement with the **scene patch file** or the world reloads. While removal of an unfinished **mod object** is still pending, only a reload clears the block.
_Avoid_: Unverified restoration

**Guarded retry**:
A repeat attempt after an edit failed while changing the scene, allowed only when no **incomplete cleanup** of the failed attempt remains.

**Capability**:
An area of patcher behavior whose required game functions and prerequisites are checked per build, so that a demonstrated incompatibility disables only that area.

**Player log**:
Railroader's log file containing the patcher's warnings and errors and, with **debug logging** enabled, its debug messages. Railroader records each row of its Log window without a second line from the patcher.

**Debug logging**:
The patcher option for recording load steps, **scene patch file** outcomes, edits and saves in the **Player log**. It is off by default.

### Scene object terminology

These are project terms for the scene objects that the patcher lists and edits, not additional Railroader definition types or Unity object types.

**Inventory**:
The **scene objects** of the **map context** that the patcher lists for inspection. Fixed rules keep the other **scene objects** out.

**Family**:
A kind of **scene object** that the patcher supports under its own rules, such as track markers, **scene spawn points** or **station map icons**. An object's family decides what an edit of it may do.

**Category**:
What a **scene object** is to a modder: Stations, Platform, Loading docks, Lights, Signs, Grade crossing, Bridge, Storage display, Water, Industry props, Trackside props, Other props, Spawn point, Starter placement, **Station map icon** or Track marker. A **scene object** that fits none of them is Unclassified.
_Avoid_: Other (for Unclassified), Station building, Industry building, Railroad service building, Road scenery

**Kind**:
What tells the objects of one **category** apart, such as Depots and Flag stops under Stations, Lamp posts and Spotlights under Lights, Crossings with signals and Crossings without signals under Grade crossing, or Speed signs, Whistle signs and **Mileposts** under Signs. Some **categories** have no kinds.
_Avoid_: Subcategory, Floodlights

**Characteristic**:
A trait of a **scene object** itself, such as its shape, independent of its **relationships**.
_Avoid_: Property, feature

**Relationship**:
A link between a **scene object** and another object: its place below or above it, or a reference that one holds to the other.

**Name fallback**:
A word in a sign's name that fills the sign's **kind** where no **characteristic**, the text its board shows included, and no **relationship** settles it. It decides nothing else.

**Place**:
A place on the map that the game names, such as Alarka Jct or Connelly Creek, and at which a **scene object** stands.

**Native map data**:
Map data that the **native map editor** edits, such as Props, native masks, Builtins, **native spawns**, turntables, tracks, industries, **native track spans** and passenger stops. The **inventory** lists no native map data.

**Track span**:
The game's word for a span of track, which this context keeps for every span. A span is either a **native track span**, in **native map data**, or a **detection span**, in the scene at an **existing crossing**.

**Native track span**:
A **track span** in **native map data**, which the **native map editor** edits, such as industry spans and passenger stop spans.

**Native spawn**:
A spawn in **native map data**, which the **native map editor** edits and calls Spawn. It is distinct from a **scene spawn point**.

**Complex**:
A top **scene object** with the **child objects** that the game holds below it and that the **group range** keeps together, such as a station's building complex, a **grade-crossing setup** or a **rail bridge construction**. The window calls it a group, which is not a **track group**, and terrain and bulk scenery are never complexes.
_Avoid_: Cluster

**Group range**:
The greatest distance at which two **child objects** can stand apart and still belong to the same **complex**. Where not all **child objects** below a top **scene object** fit, the largest set that does belongs to the **complex**.
_Avoid_: Group radius

**Separate child object**:
A **child object** that the **group range** leaves out of the **complex** above it, treated as an object in its own right and called a separate part in the window.
_Avoid_: Loose part

**Child object**:
A **scene object** below a top **scene object** that can receive its own **physical placement** or activity; the window calls it a part. A component or mesh inside one **scene object**, or an object that only carries a simple culler, is not a child object.

**Game culler**:
A game component that shows or hides objects or renderers based on the camera's view or distance. A simple culler controls its own object, a renderer culler controls renderers below it and a game-object culler controls the objects on its list.

**Culling sphere**:
The spherical region a **game culler** uses for a top **scene object** or a **child object**. A **child object** moved beyond the sphere of a culler above it gets a sphere of its own.

**Scene spawn point**:
A **scene object** that marks a player spawn location used for starting, teleporting and rescue. It is distinct from a **native spawn**.

**Teleport name**:
The name by which the teleport command finds a **mod object** made from a **scene spawn point**. Changing the name leaves the object's identity intact.

**Station map icon**:
A **scene object** that shows a station on the map.

**Station click spot**:
The invisible **child object** of a station's **complex** that opens the station window.
_Avoid_: Click volume

**Milepost**:
A **scene object** marking a mile value with a prefix and displayed text. The game caches the milepost marked as the origin for each prefix.

**Industry storage display**:
The storage piles or **log pond** whose fill shows one industry's storage.

**Scene ground mask**:
A shape on a **scene object** that affects the ground and vegetation where the object stands, called a ground mask in the window. A native mask belongs to **native map data**.
_Avoid_: Scene mask, scene terrain mask

**Lake surface**:
The visible water of a lake at its **scene object**'s position. The lake's native mask and river belong to **native map data**.
_Avoid_: Water surface

**Log pond**:
An **industry storage display** that shows stored logs floating on a **lake surface**.

**Rail bridge**:
A bridge that carries track, under Bridge in the **kind** Rail bridges.

**Rail bridge construction**:
A **rail bridge** whose top **scene object** holds a **construction controller**, which shows or hides its **child objects** as its **construction segments** change. It is a **complex** and needs its **construction segments**.

**Road bridge**:
A bridge for a road, a **complex** whose top **scene object** holds no **construction controller**. It is not a **rail bridge**.
_Avoid_: Road bridge construction

**Construction segment**:
A track segment whose construction state determines which objects a **construction controller** shows.
_Avoid_: Construction scenery segment

**Construction controller**:
A game controller that shows or hides objects according to the construction state of its **construction segments**. It sits on the top **scene object** of a **rail bridge construction** or on an object of its own, and its own position has no effect in the game.
_Avoid_: Track construction controller

**Scene marker**:
A **scene object**, such as a track marker, that the game registers under a **marker ID**.

**Marker ID**:
The identifier under which the game registers a **scene marker**. The **scene markers** that hold the same marker ID are its holders.

**Pad marker ID**:
The **marker ID** of a crossing's pad, which tells **crossbucks** that share one hierarchy path apart.

**Duplicate marker ID**:
A **marker ID** that more than one **scene marker** holds.

**ID prefix**:
The part of a **marker ID** that Scene Patcher generates before the underscore, which shows who added the marker: `SP` by default, or the prefix the modder last used. Base-game **marker IDs** have no ID prefix.
_Avoid_: Modder prefix, mod prefix

**Replacement ID**:
A new, unique **marker ID** that repairs a **duplicate marker ID** by replacing the ID of one of its holders. A **mod object** that is a **scene marker** holds a **marker ID** of its own from its placement; a replacement ID changes it.

**Starter placement marker**:
A **scene object** that a **new-game car placement** reads for its **track location**. Its object position is not used.

**New-game car placement**:
One placement of a new-game setup that places a cut of starting cars at its **starter placement marker**'s **track location**.

**Car cut**:
The cars that one **new-game car placement** places together. Its front stands at the **track point**, and the rest extends along the track in the direction that the **track location** names.

**Placement rule**:
The game's own rule for whether a setup's **car cuts** fit on the track at their **track locations**.

**Track location**:
A position that a track binding specifies by a track segment, an end and a distance from that end. A **new-game car placement** uses its **starter placement marker**'s track location independently of the marker's object position.

**Track point**:
The map position of a **track location**, which exists only if that location resolves on the loaded track. For a **starter placement marker**, this is where the front of the **car cut** stands, independently of the marker's object position.

**Named location**:
The **track location** under which the game registers an enabled, active **scene marker** by its **marker ID**. It is distinct from the marker's stored **track location**, and a marker whose location does not resolve has none.
_Avoid_: Listed track location

**Binding slot**:
The place on a **scene marker**, a **crossing pad** included, that holds its track binding; the window calls it the track binding or the **crossing pad** binding. **Crossing coverage** and **construction segments** are not binding slots.

**Crossing pad**:
A **scene object** that forms the road surface along a length of track at a crossing. Its track binding sets its position and the curve it follows, so it takes no **fixed** or **following placement** of its own.

**Wreck setting**:
The setting of a **new-game car placement** that decides whether its cars start derailed as a wreck.

**Grade-crossing setup**:
A crossing's controller with the **scene objects** below its top **scene object** other than its whistle signs, such as **crossing masts**, the bell, **detection spans** and **crossing pads**.

**Crossing mast**:
A post at a protected road crossing that carries a crossing light and a gate.

**Unprotected crossing**:
A road crossing without a crossing controller, whose top **scene object** holds one or more **crossing pads** with whistle signs and **crossbucks**. It is distinct from an **existing crossing**.

**Crossbuck**:
The X-shaped road sign beside an **unprotected crossing**.

**Bell definition**:
A definition in the game's content library of the kind Bell, which holds a bell's audio and is named by its identifier. The window calls the one that a crossing uses its bell sound.

### Editor terminology

**Scene patch editing**:
The work of making and changing **scene patches** in the patcher, as distinct from application at load. User-facing text uses plain words such as "edit", "editing" or "<thing> change" instead of this term.
_Avoid_: Authoring, patch authoring

**Outliner**:
The searchable tree of **inventory** **scene objects** in **scene patch editing**, with two **outliner views**.
_Avoid_: Object list

**Outliner view**:
One of the two arrangements of the **outliner**, By **category** or By **place**, which hold the same rows.
_Avoid_: Mode

**Milestone list**:
The searchable tree of **milestones** by kind in **scene patch editing**, with the objects that have a **milestone link** to each and the objects that each unlocks. It takes the place of the **outliner**; the window calls it Milestones.
_Avoid_: Milestone view, outliner view

**Inspection only**:
The state of an **inventory** **scene object** that no supported **family** covers and that the **native map editor** does not edit.
_Avoid_: Inspection only category

**Feature view**:
A view in **scene patch editing** that shows the map with only a chosen set of **mod features** on, which must be a set that a player can have. It changes nothing in the **mod**. The **native map editor** always opens without it, and then an object shows at the place of each of its **variants**.
_Avoid_: Preview, mode

**Problems filter**:
The filter of the **outliner** and the **milestone list** that limits that list to the objects with one of its detected **problems**.

**Problem**:
A defect of one **scene object**, or of the edited **mod**'s **modification** of it, that the modder can repair with the patcher for that object, such as a **duplicate marker ID**, a **broken binding** or a **modification** that isn't applied. A **milestone link**, **removed mark** or **completed mark** without effect, and a missing object that a **delivery milestone** unlocks, are problems of the **milestone list**. What doesn't apply because its **mod features** are off is not a problem.

**Recheck**:
The explicit action that compares an inspected **scene object** with the **scene patch file** again, applies the file's state where they differ, and lifts the block of an **incomplete cleanup** once they agree. A refresh of the **inventory** alone applies nothing.

**Inspector**:
The region of **scene patch editing** that shows the inspected **scene object**'s values, dependencies and actions.
_Avoid_: Properties panel

**Object heading**:
The **inspector**'s title for the inspected **scene object**.

**Command band**:
The commands and session status at the top of **scene patch editing**.
_Avoid_: Toolbar

**Status lamp**:
An indicator that shows session status as information, not as a command.

**Helper marker**:
The patcher's own icon that shows where an invisible **scene object** is, so that the modder can find and place it.

**Light-only object**:
An invisible **scene object** whose only output in the world is a light.

**Square marker**:
A selectable world marker for a **scene object**, or for a **complex** as a whole. A **child object** that belongs to a **complex** has one of its own only while that is an **unfolded complex**.

**Unfolded complex**:
A **complex** whose **child objects** show their own **square markers** beside the marker of the whole, so that the modder can select one of them.
_Avoid_: Expanded group, open group

**Object frame**:
The outline around a **scene object** or a **complex**, which shows within the **frame distance**.

**Frame distance**:
The camera distance beyond which a **scene object** or a **complex** shows only its **square marker**.

**Candidate**:
A **scene object**, **complex** or piece of track that the **choice list** offers for selection. No operation uses a candidate.

**Choice list**:
A list of the **candidates** that overlap where the modder clicks in the world, from which the modder selects one.
_Avoid_: Picker, popup
