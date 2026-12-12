<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Railroader Scene Patcher

This context covers scene patches supplied by mods and made through scene patch editing.

## Language

### Railroader terminology

These terms retain the meanings in Railroader's [asset-pack guide](https://docs.railroadergame.com/modding/asset-packs/), [map-modding guide](https://docs.railroadergame.com/modding/map-modding/) and [load-order reference](https://docs.railroadergame.com/modding/load-order/).

**Mod**:
An addition to Railroader that a player enables in the game's mod list, for a new game or an existing save, and can disable again, except the map-adding mod that supplies a save's map. Its package holds definitions, data, scripts or bundled assets; the game's code calls it a pack.
_Avoid_: Asset pack, MapMod

**Map definition**:
The game's identified definition of a map, which is either selectable or a map patch (see Map patch). A definition and the mod that contains it are distinct.

**Map patch**:
A map definition that the game marks as a map patch, which changes its patch target inside a save and holds only the differences from it. It applies while its mod is enabled, on a save of its patch target or of a map that has the patch target among its map layers, and is not selectable.
_Avoid_: Patch, patch map

**Patch target**:
The map a map patch changes, the last entry of its map layers, which must be a map and not another map patch; the game's docs also call it the target or target map. A scene patch file's scene target map can differ, for example the bottom map layer when the patch target is a layered map.

**Map layer**:
A map definition referenced by another map definition as inherited map content, which is source context and not another active edit target. A map patch names its patch target and any map patches it builds on in its map layers.
_Avoid_: Native map layer

**Bottom map layer**:
The lowest of all layers that the game composes for a map definition, including the layers of its map layers. A map definition without map layers is its own bottom map layer; a map patch's is the bottom map layer of its patch target.

**Terrain tile set**:
A named set of terrain tiles that forms a map's ground. A map definition that is not a map patch names every set it needs, including those of its map layers, and can use a set that another map definition brings.
_Avoid_: Tile set, terrain source

**Map**:
The map definition a player chooses when starting a new game. The save keeps that map. In running text, "map" is the ordinary word unless it means a save's map.

**Base-game map**:
The map definition that Railroader itself supplies (`rr/bushnell-whittier`), with the game's own terrain tile set, shown in the New Game list as Railroader Base Map. A map patch can name it as its patch target, and most map-changing mods apply to it.
_Avoid_: Base map, base layer

**Layered map**:
A selectable map definition that builds on other map definitions through its map layers. Terrain does not inherit through map layers, so a layered map must list every terrain tile set it needs, including those of its map layers.
_Avoid_: Map edit

**Whole new map**:
A map definition that has no map layers and supplies its own terrain tile set.
_Avoid_: Total conversion

**Map-adding mod**:
A mod that supplies a selectable map definition. A mod with only a map patch is map-changing, not map-adding.

**Map-changing mod**:
A mod whose content applies to a map it does not supply, such as the base-game map, through a map patch, a map-changing script or a scene patch file. A mod can be both map-changing and map-adding.

**Map-changing script**:
A mod's script that the game runs each time it loads map data, outside the native map editor, to change that map data before the game reads it; it is the project's name for the game's `modifyMap` handler. It is one of two ways a mod's native changes reach a save on a map it does not supply, the other being a map patch.
_Avoid_: Merge script

**Scene target map**:
The map definition that a scene patch file names. A scene patch file that names a map patch is skipped in play.
_Avoid_: Target map, target when it means a map

**Native map editor**:
The game's own map editor. It edits native map data, and only a map definition of the mod being developed.

**DLL mod**:
A mod that adds code to the game itself rather than map content. The Scene Patcher is a DLL mod.
_Avoid_: Script mod

**Load order**:
The order in which Railroader loads enabled mods. For map patches, the game also orders the map patches a map patch lists above its patch target; load order decides where no listing does.
_Avoid_: Native pack load order

### Unity terminology

Unity scene retains its meaning in Unity's [scene documentation](https://docs.unity3d.com/6000.0/Documentation/Manual/CreatingScenes.html).

**Unity scene**:
A Unity container for scene objects, including their hierarchy and components. A Unity scene is distinct from Railroader's map definition and map layers.
_Avoid_: Source scene

### Patcher terminology

These are project terms for editing and applying scene patches, not additional Railroader definition types or Unity object types.

**Scene object**:
An object in a Unity scene loaded for the map that may have physical placement, activity, logical bindings, or dependent state. A top scene object is the scene object at the top of a complex; a child object is a scene object below it.

**Mod object**:
An added object that a mod created with Duplicate from a supported scene object and rebuilds at each load from a source in the scene; its identity, placement and state are its own, and its category and kind are its source's. Unlike a modded object, it is not an existing target.
_Avoid_: Copy, duplicate (for the object), user object

**Location sign**:
A board scene object whose physical placement is independent of any logical binding to a track. The scene names these signs with "Loc:".

**Terrain output**:
Content generated for terrain tiles from the current scene state, including vegetation affected by a location sign.

**Scene patch**:
Desired changes that a supplying mod makes to supported scene objects and their relationships.
_Avoid_: Patch, patch history, movement script

**Scene patch file**:
The file in a mod that expresses the mod's scene patch. It is not the map data file of a map patch.
_Avoid_: Patch, patch document, scene-patch document, patch history

**Equal content**:
Two scene patch file texts have equal content when they say the same thing: the order of keys and members, spacing, comments, the written form of a number and the order of a modification's dependencies do not count.

**Saved**:
The state of a scene patch file whose current content and the text last read or written have equal content. A scene patch file that did not exist at load is Saved while it has no modification.
_Avoid_: Clean, unchanged on disk

**Canonical order**:
The fixed order of keys and members that a Save produces when it writes a scene patch file. Reading a scene patch file never changes its order.

**Protected scene patch file**:
A scene patch file that scene patch editing will not overwrite: one that is unreadable, in a format this version does not understand, for another map, unsafe to convert, or changed outside scene patch editing since it was read. Its content is kept until it is corrected outside scene patch editing or replaced by a fresh start.

**Fresh start**:
Replacing a protected scene patch file with a new scene patch file for the edited mod, only after explicit confirmation and a backup of the original.

**Mod value**:
A value that a supplying mod's scene patch file sets for a scene object. Without it, the scene object keeps its effective underlying state.
_Avoid_: MapMod value, authored value, authored state, authored binding, authored activity

**Physical placement**:
A scene object's position and rotation in the map.
_Avoid_: Binding

**Logical binding**:
A relationship from a scene object to another object or track whose meaning is defined by the game.
_Avoid_: Placement

**Broken binding**:
A logical binding whose stored reference names something missing from the loaded map, such as a missing segment. It is distinct from a valid but incorrect logical binding.

**Following placement**:
Physical placement defined relative to a follow anchor, so that the scene object moves with it.
_Avoid_: Track-following placement, track following, object following

**Follow anchor**:
The track location or track node that a following placement is defined relative to. A follow anchor is part of physical placement and is distinct from a logical binding.
_Avoid_: Target, follow target, binding, parent, host

**Existing target**:
A supported scene object that already exists in the map context and is identified for a scene patch.

**Modded object**:
An existing target that a supplying mod's scene patch changes. It is an existing target with a modification.
_Avoid_: Authored object

**Supported operation**:
A scene change that the patcher can edit and apply for an applicable scene object and relationship.

**Coherent operation**:
A single user-recognizable scene change with one outcome and one restoration boundary.

**Registration**:
An object's membership in a game-managed graph or other structure that makes it available to related game behavior.

**Added object**:
A scene object that a mod's scene patch adds, rather than a scene object already in the map context. Native objects that are new to a particular mod are not automatically added objects.
_Avoid_: Authored addition

**Existing crossing**:
A protected road crossing already present in the map.
_Avoid_: New standalone crossing

**Map context**:
The context against which a scene patch's targets, tracks included, are identified: in the native map editor, the edited map definition and its map layers. In a save, the map IDs in play are the loaded map and its map layers, and an applied map patch's ID is not one of them.

**Supplying mod**:
The mod that owns a scene patch file, regardless of which map definition or mod contains an existing target.
_Avoid_: Supplying MapMod, target owner

**Edited mod**:
The supplying mod that owns the selected map definition, a map or a map patch, being edited in the native map editor. Other mods can supply map layers or terrain tile sets without becoming edit targets.
_Avoid_: Active edited MapMod

**Load attempt**:
One pass in which a player's game applies its scene patches to the loaded world. Loading the same map again starts a new load attempt, which checks each modded object and added object again by its identity.

**Retained world**:
A loaded map whose scene objects a later load attempt in the same map context may find kept or rebuilt. A kept object keeps its state; a rebuilt object receives its modification as new.

**Effective underlying state**:
The state that remains for an existing target without a particular modification by its supplying mod, including the applicable native context and other retained modifications in that editing or runtime context.

**Unpatched state**:
A scene object as the map holds it before any scene patch applies. Unlike its effective underlying state, it keeps no modification of any supplying mod. A scene object's category and kind come from its unpatched state, so no edit changes them.
_Avoid_: Unpatched traits, original state

**Informational overlap notice**:
A notice that applicable scene patch files from different supplying mods attempt to modify the same resolved existing target. It indicates possible incompatibility, not a proven conflict.

**Format version**:
The version that identifies the meaning of the data in a scene patch file. It is separate from the release versions of the patcher and supplying mod.

**Checked build**:
A Railroader build for which the patcher's relevant game functions and prerequisites have been explicitly checked.

**Track group**:
A named set of track that the map enables or makes available as a whole, for example through map features.

**Progression**:
The game's unlocking of stations and industries as play advances. A progression controller switches the scene objects of a station on or off from the station's progression state.

**Map feature**:
A part of the map that the game unlocks as a whole, such as a branch, a facility or a signal system, switching on the tracks and scene objects it names.

**Group-driven activity**:
A scene object's activity as the game sets it from whether its track group is enabled, or as the game's progression or a map feature switches that object.
_Avoid_: Group-following object

**Group subscription**:
A scene object's dependence on its track group, through which enabling or disabling the group changes the scene object's activity.

**Explicit disable**:
A mod value that holds a scene object inactive, which takes precedence over later activity that the game sets from track enablement.

**Circuit**:
One detection unit of an existing crossing's controller: an island span and two approach spans, approach A and approach B, along one circuit route, whose detection spans decide when the crossing's equipment activates. Approach A and approach B are interchangeable, and a crossing over two tracks needs a circuit for each track.

**Circuit route**:
The continuous track along which a circuit's detection spans lie, from the far end of approach A through the island span to the far end of approach B. In scene patch editing a modder picks its two ends and the patcher finds the track between them to build a circuit; an existing circuit opens with its current one.
_Avoid_: Route, routed spans

**Detection span**:
A crossing's track span in the scene, which a circuit of that crossing uses to detect trains on the tracks in its crossing coverage; approach spans and island spans are detection spans. It is either one of the map's own detection spans or an owned span. The modder reaches it only through its crossing controller's circuits, not as an outliner row or a world selection candidate.

**Island span**:
The detection span of a circuit at the road, meant to cover the road on its circuit route with a short margin on each side. While any car overlaps it, moving or standing, the crossing keeps its lights on, its bell ringing and its gates down.

**Approach span**:
A detection span of a circuit that runs from the island span away from the crossing along the circuit route. When the car on it nearest the island span moves toward the crossing and would reach it within the crossing's warning time at its current speed, the crossing turns on its lights and bell, and later lowers its gates.

**Warning time**:
The time before a train reaches a crossing at which its controller acts: at the lights warning time it turns on the lights and bell, and at the shorter gates warning time it lowers the gates. Each crossing controller stores its own; on the base-game map they are 25 and 20 seconds.

**Line speed**:
The speed Scene Patcher assumes for a train on an approach span: the lowest track speed limit along it, or 45 mph, the game's default railroad speed limit, where a track sets none. An approach span shorter than the distance covered at line speed in the lights warning time warns later than the crossing intends.

**Crossing coverage**:
The tracks each circuit of an existing crossing detects, set per circuit by a supplying mod as omitted, explicitly selected tracks or explicitly detached. In scene patch editing the modder selects the tracks by picking a circuit route, never by proximity.

**Owned span**:
A detection span that a supplying mod's coherent operation constructs and registers for selected tracks. Removal and cleanup remove owned spans; the map's own detection spans are never removed.

**Detection addition**:
A circuit that a supplying mod adds at an existing crossing: an explicitly picked circuit route for its detection spans, with an identity scoped to the supplying mod. It adds detection without changing the crossing's native circuits. It is not an added object.
_Avoid_: Authored addition

**Modification**:
An entry in a scene patch file, identified by its modification ID, that holds the mod values a supplying mod sets for one existing target.

**Patcher dependency**:
A supplying mod's declared dependency on the patcher, with the minimum patcher version that the mod requires.

**Fixed placement**:
Physical placement independent of any follow anchor, fixed in map coordinates for a scene object. The recorded fixed placement of a child object in its complex is its placement when its scene object is at its map placement, and the child moves with that scene object at the same relative placement. That of a separate child object is in map coordinates.

**Owned state**:
State that a supplying mod's coherent operation constructs or registers, such as an owned span or an added object. Cleanup removes only owned state.

**Refusal**:
An edit or a modification that the patcher refuses before it changes anything, with the reason stated. Nothing needs restoring after a refusal.
_Avoid_: Rejection

**Real risk**:
A consequence that alone lets the patcher refuse an edit: a crash or exception, an unsavable or irreparable state, including a state the scene patch file would keep but the game does not, or a game error the patcher cannot catch. An edit without one, even one with no effect, is the modder's choice.

**Restored failure**:
An edit that failed after it began to change the scene, and whose captured prior state the patcher restored and verified. It is distinct from a refusal and from incomplete cleanup.

**Incomplete cleanup**:
A failed edit whose restoration the patcher could not verify. Its remaining state, such as an owned span that stays registered, is uncertain until the cleanup is verified or the world reloads.
_Avoid_: Unverified restoration

**Guarded retry**:
A retry of an operation whose mutation failed, blocked until the cleanup of the failed attempt is verified or the world reloads.

**Capability**:
An area of patcher behavior whose required game functions and prerequisites are checked per build, so that a demonstrated incompatibility disables only that area.

**Player log**:
The game's log file, `Player.log`, where the patcher writes its warnings and errors in both modes, and its debug lines while Debug logging is on. A row that the game's **Log** window shows reaches the Player log through the game, and the patcher adds no second line beside it.

**Debug logging**:
The option, in the **Scene Patcher** section of the **Mods** tab in Preferences, that adds debug lines to the Player log: load steps, the outcome of each scene patch file, edits, saves and diagnostics. It is off by default, takes effect at once, and is stored in the patcher's `settings.json`.

### Scene object terminology

These are project terms for the scene objects that the patcher lists and edits, not additional Railroader definition types or Unity object types.

**Inventory**:
The scene objects of the map context that the patcher lists for inspection. Rules that the coverage statement names keep other scene objects out.

**Coverage statement**:
The development reference, outside scene patch editing, that names each rule keeping scene objects out of the inventory.

**Family**:
A kind of scene object that the patcher supports under its own rules, such as track markers, scene spawn points or station map icons. An object's family decides what an edit of it may do. A family is named after its game class when that class carries one family, such as Milepost, Spawn point, Track span or Grade crossing controller. When one class carries several families, the family name joins the class to the game's word for the role, such as Crossing pad marker, Starter placement marker or Station map icon. Generic track marker joins the class to the game's marker type Generic: it holds the Generic track markers that no more specific family claims, and a track marker of another type that no family claims is not listed. A family with no game class of its own, such as Crossing mast, keeps its name. The window shows family names in sentence case with spaces; Milepost is one word.

**Category**:
What a scene object is to a modder: Stations, Platform, Loading docks, Lights, Signs, Grade crossing, Bridge, Storage display, Water, Industry props, Trackside props, Other props, Spawn point, Starter placement, Station map icon or Track marker. A scene object that fits none of them is Unclassified.
_Avoid_: Other (for Unclassified), Station building, Industry building, Railroad service building, Road scenery

**Kind**:
What tells the objects of one category apart, such as Depots and Flag stops under Stations, Lamp posts and Spotlights under Lights, Crossings with signals and Crossings without signals under Grade crossing, or Speed signs, Whistle signs and Mileposts under Signs. Some categories have no kinds.
_Avoid_: Subcategory, Floodlights

**Characteristic**:
What a scene object shows by itself, such as one of its components, a field value or its shape.
_Avoid_: Property, feature

**Relationship**:
A link between a scene object and another object: its place below or above it, or a reference that one holds to the other.

**Name fallback**:
A word in a sign's name that fills the sign's kind where no characteristic, the text its board shows included, and no relationship settles it. It decides nothing else.

**Place**:
A place on the map that the game names, such as Alarka Jct or Connelly Creek, and at which a scene object stands.

**Native map data**:
Map data that the native map editor edits, such as Props, native masks, Builtins, native spawns, turntables, tracks, industries, native track spans and passenger stops. The inventory lists no native map data.

**Track span**:
The game's word for a span of track, which this context keeps for every span. A span is either a native track span, in native map data, or a detection span, in the scene at an existing crossing.

**Native track span**:
A track span in native map data, which the native map editor edits, such as industry spans and passenger stop spans.

**Native spawn**:
A spawn in native map data, which the native map editor edits and calls Spawn. It is distinct from a scene spawn point.

**Complex**:
A top scene object with the child objects below it. Beyond 125 metres, Scene Patcher shows the complex with one square marker and, within the frame distance, one object frame. Its choice list offers the complex itself and its eligible objects. Examples are a station's building complex, a grade-crossing setup (also a crossing without a controller), a rail bridge construction and an industry storage display. The window never shows the word "complex"; it calls a complex a "group" in every text and control. Where a modder could take that group for a track group of the native map editor, the window's tooltip says that it means scene objects. Each child object keeps its own inventory entry and edits. Only child objects that the game holds under one top scene object form a complex, and only within its group range. When the top scene object has no geometry of its own and only one child object lies within the group range, there is no complex: that child object and the separate child objects are objects of their own. Geometry below the top scene object that belongs to no child object in the inventory counts as its own. Trees and vegetation are terrain and bulk scenery, not complexes. A scene object that holds separate complexes and has no role of its own, such as Bryson Yard, is not a complex, and the patcher does not list it.
_Avoid_: Cluster

**Group range**:
The distance of about 373 metres within which the child objects of a complex lie: the diagonal of a 1920 × 1080 view straight down from a strategy camera 250 metres away.
_Avoid_: Group radius

**Separate child object**:
A child object outside its complex's group range, by the map's placement or because a modder placed it there. Scene Patcher treats it as an object of its own: what a modder does with the complex leaves it as it is. It keeps its complex's category, and its own kind only when its own category is the same; otherwise it takes the complex's kind. While its complex exists, the window calls it a separate part.
_Avoid_: Loose part

**Child object**:
A scene object below a top scene object that can receive its own physical placement or activity. The window calls a child object a "part". A component or mesh inside one scene object is not a child object. A child object that only carries a simple culler (the game's SimpleCuller) and has no renderer, collider, light, storage pile or log pond of its own is not an editable child object: the child objects it holds stay listed and are edited under their top scene object.

**Game culler**:
A game component that culls the objects it covers: the object it stands on, the renderers below it, or the objects on its list. Its three kinds are the simple culler, the renderer culler and the game-object culler.

**Culling sphere**:
A sphere, with a centre and a radius, that the game keeps for culling the objects it covers. A game culler holds one for its top scene object or child object, and a child object that a move takes out of the sphere of a culler above it gets a culling sphere of its own.

**Scene spawn point**:
A scene object that marks a player spawn location used for starting, teleporting and rescue. It is distinct from a native spawn.

**Teleport name**:
The name a mod object made from a scene spawn point has as its object name in the game, by which the console's teleport command finds it. It is a value of the mod object's modification; the mod object's identity stays its target path.

**Station map icon**:
A scene object that shows a station on the map.

**Station click spot**:
The invisible child object of a station's complex that opens the station window.
_Avoid_: Click volume

**Milepost**:
A scene object that the game shows as a mile marker, with a prefix, a mile value and displayed text. A milepost with the origin flag is the origin of its prefix, and the game caches that origin.

**Industry storage display**:
The storage piles or log pond whose fill shows one industry's storage.

**Scene ground mask**:
A mask component that the game holds on a scene object and that registers a shape in the game's terrain system where the object stands, shaping the ground and the vegetation there. A native mask, which the native map editor edits, is a different thing.
_Avoid_: Scene mask, scene terrain mask

**Lake surface**:
A water mesh that the scene saves for a lake and that the game draws where its scene object stands. The lake's native mask and river are native map data.
_Avoid_: Water surface

**Log pond**:
The game's bulk scenery component for an industry's logs on water, in an industry storage display beside its lake surface.

**Rail bridge**:
A bridge that carries track, under Bridge in the kind Rail bridges.

**Rail bridge construction**:
A rail bridge whose top scene object holds a construction controller, which shows or hides its child objects as its construction segments change. It is a complex and needs its construction segments.

**Road bridge**:
A bridge for a road, a complex whose top scene object holds no construction controller. It is not a rail bridge.
_Avoid_: Road bridge construction

**Construction segment**:
A track segment that a construction controller reads to show or hide the objects its entries name. A rail bridge construction needs its construction segments.
_Avoid_: Construction scenery segment

**Construction controller**:
The game's controller that sets the activity of the objects its entries name whenever the construction state of its construction segments changes. It stands on the top scene object of a rail bridge construction, or on an object of its own, such as Ela Bridge Scenery. Its own position has no effect in the game.
_Avoid_: Track construction controller

**Scene marker**:
A scene object, such as a track marker, that the game registers under a marker ID.

**Marker ID**:
The identifier under which the game registers a scene marker. The scene markers that hold the same marker ID are its holders.

**Duplicate marker ID**:
A marker ID that more than one scene marker holds.

**ID prefix**:
The part of a marker ID that Scene Patcher generates before the underscore, which shows who added the marker: `SP` by default, or the prefix the modder last used. Base-game marker IDs have no ID prefix.
_Avoid_: Modder prefix, mod prefix

**Replacement ID**:
A new, unique marker ID that repairs a duplicate marker ID by replacing the ID of one of its holders. A mod object that is a scene marker holds a marker ID of its own from its placement; a replacement ID changes it.

**Starter placement marker**:
A scene object that a new-game car placement reads for its track location. Its object position is not used.

**New-game car placement**:
One placement of a new-game setup that places a cut of starting cars at its starter placement marker's track location.

**Car cut**:
The cars that one new-game car placement places together. Its front stands at the track point, and the rest extends along the track in the direction that the track location names.

**Placement rule**:
The game's own rule for whether a setup's car cuts fit on the track at their track locations.

**Track location**:
The place on a track that a track binding names, as a segment, an end and a distance along it. A starter placement marker's track location is the one its new-game car placement reads. It is distinct from the marker's object position.

**Track point**:
The map position on the loaded track where a track location lies. A track location that does not resolve on the loaded track has no track point. For a starter placement marker, it is where the front of the car cut stands, not the marker's object position.

**Named location**:
The track location under which the game registers an enabled, active scene marker by its marker ID. It is distinct from the marker's stored track location, and a marker whose location does not resolve has none.
_Avoid_: Listed track location

**Binding slot**:
The place on a scene marker, a crossing pad included, where the marker's track binding is held and edited on the Connections tab. Crossing coverage and construction segments are not binding slots.

**Crossing pad**:
A scene object that forms the road surface along a length of track at a crossing. Its track binding sets its position and the curve it follows, so it takes no fixed or following placement of its own.

**Wreck setting**:
The setting of a new-game car placement that decides whether its cars start derailed as a wreck.

**Grade-crossing setup**:
A crossing's controller with the scene objects below its top scene object other than its whistle signs, such as crossing masts, the bell, detection spans and crossing pads.

**Crossing mast**:
A post at a protected road crossing that carries a crossing light and a gate.

**Unprotected crossing**:
A road crossing without a crossing controller, whose top scene object holds one or more crossing pads with whistle signs and crossbucks. It is distinct from an existing crossing.

**Crossbuck**:
The X-shaped road sign beside an unprotected crossing.

**Bell definition**:
A definition in the game's content library of the kind Bell, which holds a bell's audio and is named by its identifier.

### Editor terminology

**Scene patch editing**:
The work of making and changing scene patches in the patcher, as distinct from application at load. User-facing text uses plain words such as "edit", "editing" or "<thing> change" instead of this term.
_Avoid_: Authoring, patch authoring

**Outliner**:
The searchable tree of inventory scene objects beside the inspector in scene patch editing. It has two views, By category and By place.
_Avoid_: Object list

**Outliner view**:
One of the two arrangements of the outliner: By category, which lists category, kind, place and then the objects, or By place, which lists place, category, kind and then the objects. Both views hold the same rows.
_Avoid_: Mode

**Inspection only**:
The state of an inventory scene object that no supported family covers and that the native map editor does not edit. The outliner lists it under its category, marked inspection only, and the Object tab gives the reason it is not yet supported.
_Avoid_: Inspection only category

**Problems filter**:
The outliner filter that limits the list to scene objects with a detected problem.

**Problem**:
A defect of one scene object that the modder can repair with the patcher for that object, such as a duplicate marker ID or a broken binding.

**Recheck**:
The explicit action that compares an inspected scene object with the scene patch file again, applies the file's state where they differ, and lifts the block of an incomplete cleanup once they agree. A refresh of the inventory alone applies nothing.

**Inspector**:
The region of scene patch editing that shows the inspected scene object's values, dependencies and actions.
_Avoid_: Properties panel

**Object heading**:
The inspector's title for the inspected scene object.

**Command band**:
The commands and session status at the top of scene patch editing, split at the column divider into status lamps over the outliner and object commands over the inspector.
_Avoid_: Toolbar

**Status lamp**:
A colored dot with a state word that shows session status as information, not as a command.

**Guided mode**:
An inspector mode that completes one supported operation for a pinned target through the Target, Values, Review and Apply steps.
_Avoid_: Wizard

**Guided task**:
One supported operation carried out in Guided mode, with its own pinned target and draft.

**Helper marker**:
The patcher's own icon that shows where an invisible scene object is, so that the modder can find and place it. The icon tells what the object is, such as a spawn point, a crossing bell or a light-only object, and is generic for every other invisible object; it comes with the object's square marker.

**Light-only object**:
An invisible scene object whose only output in the world is a light, such as the Spotlight Outdoor groups.

**Square marker**:
A square that marks a scene object in the world or a complex beyond 125 metres. An object's marker carries a plus. A complex's marker carries its own symbol. A click that picks an object's marker makes the object the candidate. A click that picks a complex's marker opens its choice list.

**Object frame**:
The outline around a scene object in the world, or around a complex beyond 125 metres, which shows within the frame distance.

**Frame distance**:
The camera distance beyond which a scene object or a complex shows only its square marker.

**Candidate**:
The scene object that a click or a choice from the choice list proposes, framed in blue, before Confirm makes it the inspected object. A candidate in a complex beyond 125 metres shows its own square marker and object frame. No operation uses a candidate.

**Choice list**:
The native dropdown for overlapping square markers or a picked complex. It opens beside the pointer and then stays beside the object it was opened for while the camera moves. A complex's list starts with the complex itself, followed by its eligible objects. When square markers overlap, the list includes the choices for each marker. Selecting a row makes its object the candidate.
_Avoid_: Picker, popup