<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Inspect scene objects

In the native map editor's icon strip, click **Scene Patcher**. If the strip has no room, click the floating **Scene Patcher** button. Check **Diagnostics** in **Session details** for the reason.

By default the window opens at the left edge, below the native map editor, and extends to the bottom. Its default width is 734 UI units or the native map editor's width, whichever is greater. If the minimum height doesn't fit there, as on a 1080-pixel-high screen, the window opens at the top right below the button strip and status readout.

Drag the title bar to move the window. To close it and cancel a pending world choice, click its close button or the **Scene Patcher** icon again. The window remembers its position and size. If a change to the screen or UI scale leaves it partly off screen, it moves back into view.

The window needs at least 704 by 470 UI units. The tab body and message area scroll separately. If the window was open when you left the native map editor, it reopens after the world loads when you return.

Hold the pointer over a title-bar icon to see its name.

- **?** opens help for the whole window.
- **Reset layout** restores the default position and outliner width, and moves help and **Session details** beside the window. From the compact window, it returns to the full window and resets the compact position and height for next time.
- **Session details** shows the edited mod's scene patch file, the scene patch file check, diagnostics, and any world choice candidates. You can move and resize this separate window. It closes with **Scene Patcher** and keeps its position.
- **Compact window** switches to the compact window. Click **Full window** to switch back.

### Use the compact window

Click **Compact window** for a narrow window at the bottom right that leaves more of the world visible. It keeps your tab or guided task, inspected object, pending world choice, and placement in progress.

The compact window shows the controls and values for the active task.

- **Refresh** with the two status lamps, and **Select in world**, **Focus**, **Clear**, and **Copy ID**.
- The object's name and state, with the current tab or **Guided**.
- Values for the active tab, such as position, rotation, **Enabled**, or the track binding. **Placement** keeps its own controls.
- Six lines of messages and one action row. During a world choice, the row shows **Confirm**, **Cancel**, **Focus**, and **Details**.
- The object count, **Hide outliner**, and six outliner rows by default.

The compact outliner uses the view, search, and filters from the full window. An active search or filter turns its count amber. To change the tab, mode, view, or filters, or to finish a guided task, switch to **Full window**.

The compact outliner shows whole rows and scrolling stops at a row boundary. Making the window taller adds rows when there's room for a full row. The message area uses the remaining height. Click **Hide outliner** to shorten the window or **Show outliner** to see the rows again.

The full and compact windows keep their own positions and sizes across UI-scale changes. The compact settings last until you leave the editor or click **Reset layout**. A new session starts in the full window at its saved position. When you return to the full window, help and **Session details** move beside it. **Version choice** and **Repair** also open the full window.

Click **Refresh** to reread the loaded scene, the edited mod's supplied definitions, and the stored target identities. This updates what you can inspect. To apply, repair, or save changes, use the action for that task.

Above the outliner, **Refresh** sits beside the inventory and save status lamps. **Current** and **Saved** are green. **Stale**, **Paused**, **Unsaved**, and **Blocked** are amber. Check each lamp's tooltip for the reason. While the scene patch file is protected, the save lamp doesn't show **Saved**. It shows **Blocked**, or **Unsaved** if there are changes to save. If file trouble paused inspection, resolve it before editing.

Above the inspector are **Select in world**, **Focus**, **Clear**, and **Copy ID**. Click **Clear** to end inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay. Selecting the inspected row normally does the same. In guided **Values** or **Review**, use either action to cancel a pending world choice and keep your target and draft. If no choice is pending, the footer or tooltip explains why. To cancel the guided task, click **Inspector**.

With the pointer over the window, press <kbd>Esc</kbd> to close a choice list first. Each further press cancels one pending drag, world choice, gizmo, or snap without ending inspection. In the world, <kbd>Esc</kbd> cancels a pending choice or active gizmo.

Check an unavailable command's tooltip for the reason. Finish a pending choice before clicking **Select in world**. Inspect an object to use **Focus** or **Copy ID**. **Copy ID** also needs a readable scene patch file. **Clear** needs an inspected object or pending choice.

Click a **?** to open its help beside the window. Each **?** opens its own help at the same width and position. Only one help window can be open at a time. Scroll long help with the mouse wheel or scroll bar. Help keeps the native map editor's close button accessible and adjusts when the UI scale changes. To close it, click the same **?** again or close the help window. Changing tabs closes the previous tab's help.

Use the outliner's search field to find objects. The count shows how many match. **By category** and **By place** arrange the same rows. Click **?** for help or **Collapse all** to close the folders. During a search, folders stay open. Clicking **Collapse all** then closes them when you clear the search. Use a filter to narrow the results.

- **All** shows all objects.
- **Changed** shows objects the edited mod changes.
- **Disabled** shows the disabled objects. An object that is only inactive because its parent is disabled isn't shown.
- **Problems** shows objects with a detected problem.

If the game creates all the objects Scene Patcher checks after the map starts, the outliner explains why there are no editable objects.

Click **Fit** to widen the outliner for most names, up to 40 percent of the window. If they need more space, the **Fit** message gives the required and available widths in UI units. Widen the window or drag the divider to adjust the column. The notes below the outliner explain how to use native Undo, Redo, and Save, when to refresh, and what a reload does to history.

The **Placement** tab opens in **Follow** if the object follows a track, or **Numeric** otherwise. Click **Inspector** or **Guided** to switch between inspection and guided tasks. See [complete a guided task](completing-guided-tasks.md).

Hold the pointer over the object name to see its full path. Below the name, the heading shows the object's kind in small grey text. It calls a part **Part**, as world selection does. The next line shows the object's state, with the **Inspector** and **Guided** switch at its right: `+ ADDED` for an object this mod adds, `* CHANGED` for a changed object, and `× REFUSED` or `× NOT APPLIED` for a modification that does not apply. It also shows the problem count in red and **Inactive** when applicable. If the window is too narrow for the whole state, the problem count shows only its number. Hold the pointer over the state to see it in full.

The **Object** tab starts with **Origin**. For an object in the outliner, **Category** shows where the tree lists it, including its kind when the tree uses kind folders. For example, a speed sign can show `Signs / Speed signs`. In the compact window, **Origin** and **Category** share a line.

The **Object**, **Placement**, **Connections**, and **Changes** tabs each start with a short description and a **?** button. Scroll within a tab to read more. Its action row stays below it.

Use **Remove modification** or **Recheck** from the footer of any tab. Scroll the message area to see older messages.

The first message says what needs attention, such as a world choice, gizmo, or snap, or explains why editing is unavailable. Below it, the last result or refusal names its action. A later result from the same action, such as terrain output, appears above that result.

Starting another action, using native Undo or Redo, or inspecting another object clears the previous result. A gizmo result keeps an earlier **Copy ID** result. Changing the tab or placement mode clears that tab action's result, but keeps **Remove modification** and **Recheck** results. During world selection the footer shows **Confirm**, **Cancel**, **Focus**, and **Details**, and tab actions pause. An active gizmo puts its **Cancel** button in the footer.

For an object that is itself switched off, **Disabled** lists it and **Detected problems** shows only a modification that isn't applied, a lost follow anchor, or a crossing pad that can't be rebuilt. A starter placement marker shows its other problems too. An object hidden by a game culler because it is far away can still be active.

- A crossing pad needs a binding to a segment that exists.
- A starter placement marker needs a binding even when disabled because a new-game setup reads it. See [starter placement markers](#starter-placement-markers).
- A Generic marker, for example a yard limit, speed, station, or whistle sign or a milepost, can have an empty binding. **Connections** shows a **Marker binding note**. A missing segment still counts as a problem on an enabled object. See [repair track bindings](repairing-track-bindings.md).
- An active Generic track marker with a shared marker ID shows a problem if it accepts a replacement ID. To give one holder a unique ID, see [repair a duplicate marker ID](repairing-duplicate-marker-ids.md). An inactive holder still lists the shared ID under **Dependencies**. Check **Detected problems** for why editing is unavailable and whether the marker offers a repair.
- A location sign has no track binding and no binding problem.

A problem is a defect you can repair, such as a broken binding. The **Object** tab also shows information that doesn't count toward **Problems**.

- **Supported edits** explains why an edit is unavailable, for example when the object's identity still matches more than one object. The control's tooltip gives the same reason. You can inspect each row.
- An object with no edit in Scene Patcher or the native map editor can have an `inspection only` row under its category. Find it with search or with **All** or **Disabled**. The **Object** tab gives the reason. A named category can still list it as **Group**.
- **Inspection notes** reports what Scene Patcher couldn't read or check, such as a segment or an incomplete reference scan.
- **Information** shows results such as why the detection of a particular crossing cannot be edited. See [detection that no longer fits its track](correcting-crossing-coverage.md#detection-that-no-longer-fits-its-track).

The inventory leaves out scene objects under `CTC`, `CTC Auxiliary`, `Setups`, `Ops`, `MapFeatures`, `Progressions`, `MapManager`, and `Editor Directional Light`, except for starter placement markers the game uses. It also leaves out signals, unused starter placement markers, `Map.json` objects such as water, coal, and diesel facilities, map labels, runtime-created objects, the builder photo rig, and objects without a renderer, collider, or light that no family covers. To see detection spans, use the crossing controller's **Connections** tab.

Use [world selection](select-world-targets.md) to find an object by its marking or check a replacement candidate against the track and scene.

## Find and inspect an object

Search matches what a row shows and the object's own identity: its name and shown number, its category, kind, crossing, and place, its full path, and its marker ID. Text that names other objects, such as bindings, dependencies, and problems, doesn't match. To list objects with problems, use the **Problems** filter. For example, search for `Speed - Ela Bridge (1)` or expand **Bridge** > **Rail bridges** to find Ela bridge and its controller. **By category** uses category and kind. **By place** starts with the object's place. Select the object's row to inspect it. Its folders open the first time you inspect it. If you move an object more than 500 meters from its map position, the outliner lists it under the nearest place, opens the new folders, and keeps it selected.

Markers before the name show the object's state:

- A red `!` marks a detected problem.
- An amber `*` marks an object this mod changes.
- A red `×` marks an object whose modification in this mod is refused or otherwise not applied.
- A green `+` marks an object this mod adds.

The native map editor puts `*` and `+` at the end of names. The outliner puts them first so they're visible on long rows. The state line repeats the state as `* CHANGED`, `× REFUSED`, `× NOT APPLIED`, or `+ ADDED`. For a modification marked `×`, check **Changes** for why it didn't apply or what remains after a failed cleanup.

Check the **Unsaved** lamp for changes you haven't saved. `* CHANGED` means the scene patch file changes the object. If you set a value to what the object has without this mod, Scene Patcher removes that setting from the modification. It enables the edit control when your entry differs from the current value.

A category uses kind headings when at least half its objects share a kind with another object. For example, **Bridge** can show **Rail bridges** and **Road bridges**. Find parts under their group. See [selecting in the world](select-world-targets.md).

The outliner shows an inactive object's name in italics and adds `inactive`. Hold the pointer over any row for its name, path, category, kind, place, and any restrictions, modifications, or problems. Click a tab for the object's values.

- **Object** shows its scene, component, structure, and path, whether it is **Enabled**, its supported edits, detected problems, and dependencies.
- **Placement**, in **Numeric** mode, shows its position in map coordinates and rotation in degrees. Editable objects have six fields. Other objects have two lines of text.
- **Connections** shows observed bindings. Generic track markers, mileposts, and crossing pads have a track binding section. Starter placement markers use their own controls for the starting track location.

Click **Copy ID** to copy the object's identity as JSON. The footer names the object you copied. With **Debug logging** on, the Player log names it too. Check **Supported edits** separately to see what you can change.

### Objects that share a hierarchy path

Two objects can share a hierarchy path, such as `Loc:` signs at opposite ends of a place or both `Speed - Alarka Branch` signs. The outliner appends numbers such as `Loc: Andrews (1)` and `Loc: Andrews (2)`. Main-line numbers run from Andrews toward Sylva. On the Alarka branch they run from Alarka toward Alarka Jct. Scene Patcher numbers objects by where the map places them, so a move keeps the number and the game's name and path.

A shared path needs a key to identify one object. Under **Identity**, check **Target marker ID**, **Target map position**, or **Pad marker ID** as applicable. **Copy ID** includes the corresponding `markerId`, `mapPosition`, or `padMarkerId`. See [objects that share a hierarchy path](scene-patch-file-v1.md#objects-that-share-a-hierarchy-path).

On a rail bridge, the **Connections** tab shows construction segment IDs and flags segments that no longer exist. The problem belongs to the construction, while its parts show the reference. See [repair the construction segments of a rail bridge](repairing-construction-segments.md). A binding can still name an existing but unintended segment. Compare the displayed IDs and placement with the world.

Under **Scene patch file check** in **Session details**, you can read definitions with missing or ambiguous targets, missing modification dependencies, or an unreadable scene patch file. Check the referring definition for the reason. A missing or ambiguous target can't be selected for an edit.

## Starter placement markers

In a new company game, each car placement reads its starter placement marker's track location. The cut starts at that point and extends toward the named end of the segment. The marker itself can stand hundreds of meters from the cars.

Find these markers under **Starter placement**. Each has one row.

- A marker referenced by an active setup has a row even if the marker is disabled. The game reads it when you start a new game.
- A marker used only by disabled setups has no row.
- An unused marker under `Setups` has no row.
- An unused marker elsewhere can still appear in **Generic track marker** if its type is Generic.

On the **Object** tab, **Used by** names the setups, car placements, cars, and wreck settings that read the marker. An empty binding or a missing segment counts as a problem even when the marker is disabled.

When you inspect a starter placement marker, the track point and direction ribbon turn gold. The point shows **Front of the car cut**. If Scene Patcher can't read the length, it shows only **Track point**. On the **Placement** tab, **Track point** gives its map coordinates.

Click **Focus** to move the camera to the track point. If the segment is missing or the stored distance is past its end, check the **Focus** tooltip for the reason. Both count as a binding problem. A car cut that doesn't fit on the track counts as a problem too.

If Scene Patcher can't read the new-game setups, the inventory has no starter placement rows. After **Refresh**, check the markers' inspection notes or **Diagnostics** in **Session details**.

To change the cars' starting location or wreck setting, use the **Connections** tab. See [place a starter placement marker on the track](placing-starter-markers.md). The **Move**, **Rotate**, **Follow**, **Disable**, and **Enable** controls change the marker itself. The setup still reads its track location when it places cars.

## Focus and refresh

Click **Focus** to move the camera to the inspected object's frame center. A group uses its group frame. An invisible object uses its position. A marker the game doesn't move with its floating origin uses its position in the scene. For a [starter placement marker](#starter-placement-markers), **Focus** uses its track point. Focus works while the inventory is stale. If the object is missing, check the message under **Focus**. A camera jump can move the floating origin or load terrain. The object's map coordinates still identify its placement.

Scroll or drag inside the window to control the window. A drag that starts there stays with the window until you release the mouse. Outside the window, use the normal world controls.

**Stale** means Scene Patcher hasn't read the inventory or found a change in the scene or the edited mod's file. Save leaves the inventory current. Formatting-only changes such as spacing or member order keep the file's content equal.

Check the lamp's tooltip, **Session details**, or the Player log for what changed or what Scene Patcher couldn't check. You can still inspect an outliner row and use **Focus**. Refresh before editing. Until then, **Detected problems** shows the results of the last refresh, except for modifications that aren't applied, lost follow anchors, and crossing pads that can't be rebuilt, which stay up to date.

**Runtime state** on the **Object** tab shows values the game manages while it runs, such as culling and audio references and the enabled flag of a crossing bell's audio player. These changes keep the inventory current.

**Dependencies** and **Runtime state** on the **Object** tab start with short lines. Each object in the hierarchy has a line with its relative path or **This object**, then its components, for example `Gate: CrossingGate, MeshRenderer`. Other lines come first as written. Click a heading or its triangle to show each component's scene, full path, and type. Click it again to return to short lines.

While the window is open, Scene Patcher checks part of the scene each frame. It starts another pass two seconds after the last one ends, so larger scenes can take longer to mark stale. It also checks supplied scene patch files every two seconds. To update the displayed values, click **Refresh**.

Before an edit, Scene Patcher compares the entire scene with the last inspection. Click **Refresh** after native edits, Undo or Redo, activity changes, or scene patch file changes. Refresh keeps the inspected object if it and its component still exist and rereads the supplied files.

**Focus** uses the inspected object, even if another object has the same path. Before applying an edit, Scene Patcher verifies that the target still resolves to one object in the same map context and that its inspected values still match.

## Coverage and dependencies

| Family or ownership path | Inventory coverage and editing route |
| --- | --- |
| Generic track markers, including yard limit and station signs | A marker of type Generic belongs here if no other family claims it. Supported Generic markers use `track-marker-v1`. See [repair, replace, or detach a track-marker binding](repairing-track-bindings.md). Shared IDs appear under **Dependencies**, with each holder's activity and registration. See [markers with a duplicate marker ID](repairing-track-bindings.md#markers-with-a-duplicate-marker-id) and [repair a duplicate marker ID](repairing-duplicate-marker-ids.md). |
| Mileposts | The inventory records the binding, prefix, origin, mileage, and dependencies. A supported `milepost-v1` lets you edit placement, activity, and binding while keeping the model and mile value. See [reposition or rebind a milepost](repositioning-mileposts.md). |
| Visuals linked to track groups | The inventory records a track-relative object's target, offset, terrain snapping, and group-driven activity. Construction-controlled objects keep separate construction segments and target relationships. |
| Crossing pads | A pad uses a marker and generated curve mesh. Supported pads use `crossing-pad-v1`. A binding edit rebuilds the pad. See [rebind a crossing pad and regenerate its geometry](rebinding-crossing-pads.md). |
| Crossing without signals | Select the crossing's own row to inspect its `UnityEngine.Transform` component and `crossing-object-v1` structure. Its crossbucks and pads appear beneath it. Use **Placement** to move or rotate the crossing or make it follow a track. See [move a crossing as a whole](moving-scene-objects.md#move-a-crossing-as-a-whole). |
| Crossing detection | Select the controller to see its circuits and spans. A supported controller uses `crossing-coverage-v1`. See [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md) or [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup). Spans Scene Patcher owns appear in the scene under `CrankyAnt Scene Patcher crossing coverage`. |
| Existing crossing equipment | A mast's row covers the light and its attached gate. A crossing controller's bell has its own row. Supported equipment uses `existing-crossing-mast-v1` or `existing-crossing-bell-v1`. See [move or disable an existing crossing mast or bell](moving-crossing-equipment.md). For detection spans, open the controller's **Connections** tab. Check detection, lights, and sound in the game. |
| Location signs | A supported location sign has a renderer culler and a circle map mask. See [move a location sign with its terrain effects](moving-location-signs.md). Check **Supported edits** when an action is unavailable. |
| Group | Scene-saved top objects below `World` can qualify through renderers, colliders, lights, piles, or ponds if no other family lists them. A supported group uses `scene-object-v1`. Its listed parts use `child-object-v1`, including parts with scene ground masks. See [move or disable a group and its parts](moving-scene-objects.md). An `inspection only` group gives a reason and has no part rows. |
| Spawn points | Find loaded `Character.SpawnPoint` objects such as those under `World/POIs`, with their names, priorities, and start setups. Their structure is `spawn-point-v1`. For edits and uses, see [move player spawn points](moving-spawn-points.md). Native spawns in `Map.json` stay with the native map editor. |
| Station map icons | Each `UI.Map.MapIcon` under `World/Map Labels/Station Icons` has its own row with `station-map-icon-v1`. The container and runtime-created icons have no rows. See [move or disable a station map icon](moving-station-map-icons.md). |
| Retained bridges and construction scenery | The Ela bridge culler and separate `Game.Mow.TrackConstructionScenery` controller have their own entries. The controller lists its segments, construction states, and objects it controls. You can edit placement and [construction segments](repairing-construction-segments.md). Disabling it would stop its objects from following construction state. |
| Generated track trestles | The two `AutoTrestle` controls near Ela belong to the native track geometry, separate from the retained bridge. |
| Industry and passenger spans and map object anchors | Use the native map editor for OpsDTO spans and MapObjectSpawner anchors, including P7ec/Pfaj, Wilmot, and Sox. The Ela passenger span is native operations data. The FUSE warning was from an earlier game version. |
| Player-created signs | Use the native sign editor. |
| Missing object configurations or industry definitions | The Sylva diesel stand and Bryson textile cases concern native map data. No scene object repair applies to those cases. |
| Signals, CTC, and interlocking | These edits are outside Scene Patcher's coverage. A detection span does not enable them. |

Refresh reads loaded objects, including inactive ones. Dependencies include child components, serialized relationships, and direct references in loaded components. Scene Patcher may miss references by ID or through another object. If a field or graph is unavailable, check **Inspection notes** for the limit. To verify a binding, compare its actual reference with the intended track or object.
