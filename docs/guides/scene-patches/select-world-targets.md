<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Select targets in the world

In the native map editor, use world markings to inspect a scene object or select a target for an edit. You can select inactive objects too.

## Select an object for inspection

1. Open **Scene Patcher** in the native map editor.
2. Click **Select in world** in the command band.
3. Click an object's square marker, object frame, or identity label to make it the candidate.
4. Check the candidate, then click **Confirm** in the footer to inspect it.

Click the `+` at the object's position. If you click inside overlapping frames without hitting a `+`, Scene Patcher uses the nearest `+` on screen. The candidate turns a stronger blue under the pointer and stays blue after the click. When you confirm, its frame and square marker turn gold. On the **Placement** tab, **Numeric** shows the inspected placement of an editable object.

Check **World choice** in the footer to see what to choose. A click on a marker, label, or frame can make the object the candidate. Other clicks reach the native map editor and its objects, such as a station agent.

After you click a candidate, the footer names it in blue. Click **Details** to show its scene, path, component, and any binding identifiers. Click **Details** again to hide them.

## Choose between overlapping markings

When `+` markers are closer than half a marker, a click can open a numbered choice list. The footer gives the candidate count and asks you to select a row. Each row starts with a name that distinguishes the object. Select a row to make its object the candidate.

Hover over a row to highlight it and show the candidate in blue in the world. You can also hover over its `+`. A track shows a ribbon and an object shows a frame. Press <kbd>Esc</kbd> to close the list and continue selecting in the world. You can move the camera while the list is open. The list stays anchored to the object you clicked and appears again if the object leaves and re-enters the view. Scroll a long list with the mouse wheel. Each notch moves three rows, as in the outliner.

## Read the world markings

Use the marking color to tell a candidate from an inspected object or confirmed target.

- Blue marks the candidate. After the list closes, the label shows `Candidate: <name> (<family>)`, such as `Candidate: Ela Station (Station map icon)`. After you confirm, the state line shows that family.
- Gold marks the inspected object with an object frame and a square marker at its center. Check the inspector for detected problems.
- Green marks a confirmed target until you use or withdraw it. The label starts with `Confirmed choice: …` and appears while you inspect the object you chose it for. To see the current track binding or follow anchor again, use or withdraw the confirmed target.

Labels have opaque backgrounds and stay the same size as you zoom. Scene Patcher keeps markings and labels clear of native windows and controls.

Within 500 meters of the camera, an object shows its frame. Farther away, its square marker stays clickable and keeps the frame's color. Any label stays visible. The inspected object keeps its gold frame and square marker at every distance. An object with nothing visible to frame shows a [helper marker](#helper-markers-for-invisible-objects).

Labels sit below their markers. Scene Patcher moves a label to the side or above if it would cover another marker or native window. Use an inactive object's square marker or label to select it. If the inspected object also has a label during a replacement choice, it starts with `Inspected: …`.

### What an object frame includes

Scene Patcher frames the object's renderers, including those hidden by distance culling. It leaves out smoke, water spray, light beams, invisible shadow casters, lower levels of detail, and switched-off renderers and objects. A static-batched building part counts after it appears with the markings for the first time since loading the map. The frame then keeps its size and shape as you zoom or the game culls the object.

The square marker stays at the center of the frame as you zoom or turn the camera, even if the frame is too large for the center to stay in view. A crossing pad's frame covers its full length along the track, including its ends at the road.

A crossing's frame covers its listed masts, gates, bell, and pads if it has a controller, or its crossbucks and pads if it doesn't. The box aligns with the first pad, regardless of the controller's rotation or the camera angle. It excludes whistle signs and detection spans and extends below ground when needed. For example, the frame at US19 Gov Island grew to include a mast that moved about 300 m. Each mast, bell, and pad also has its own frame.

The square marker sits at the center of the frame. The **Placement** tab and gizmo use the center of the parts that move together. The track binding places each pad separately, so the gizmo can appear beside the crossing's square marker.

The frame includes the object at the square marker and nearby objects below it. A distant or much larger child stays outside that frame. A group, such as a station building with its platform and lamps, has a single frame around its objects.

For a group, **Placement** shows the center of the group frame. For a crossing, it shows the center of the parts that move together. The game loads some buildings, such as the flag stops at Rhodo and Cochran, only when the camera is near. This can shift the frame center and the displayed position by about a meter without moving the group. Any unapplied values still use the center that was current when you entered them.

The frame turns with the object. A click inside the screen area around an angled frame selects the object only if the click lands inside the frame.

The frame for bridge construction scenery encloses the objects it shows and hides, excluding objects with their own inventory entries. If none remain, a [helper marker](#helper-markers-for-invisible-objects) marks the scenery's own pivot.

A frame stays visible when the object fills the view. It extends past the square marker even for a small or distant object.

The frame stays a single box where the object meets terrain or ballast.

- A post's frame leaves out its buried foot.
- A part's frame ends at the bank it extends into.
- On a slope, the bottom of the box reaches the lowest ground under the part.
- A bridge over a valley keeps its full frame. Track on the deck and water under the bridge never cut it off.

### Helper markers for invisible objects

A helper marker shows where an object without a visible model stands. The `+` marks its pivot at the position on the **Placement** tab. The icon around it identifies the object.

- A spawn point such as `World/POIs/Alarka` has a standing figure with the square marker as its body.
- A crossing bell has a bell icon around the square marker.
- A light-only object, such as a `Spotlight Outdoor` group at Whittier, has a ring of light rays.
- An object with only colliders, such as a click spot, has a frame around its colliders. The frame extends below ground if needed. The `+` stays on the pivot, which may be at the edge.
- An object with only switched-off renderers, effects, or shadows also has a helper marker.

Objects without a spawn point, bell, or light icon use a generic icon with four corner brackets around the square marker.

The white icons keep the same size on screen at every distance, like the game's station map icon. They mark the object's position. Beyond 500 meters, the spawn point and crossing bell icons appear at once. Other icons appear after Scene Patcher has measured the object once.

To find or change an invisible detection span, select its crossing controller and open the **Connections** tab. Detection spans have no world marking or outliner row of their own. See [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md).

A static-batched building part that hasn't appeared since the map loaded has a small frame around its `+` until it appears.

The collider frame includes the collider at the pivot and any nearby colliders of comparable size. It includes a trigger zone only if there are no other colliders and always excludes terrain colliders.

When there are no colliders, the helper marker has a small frame around its `+` within 500 meters of the camera. Farther away, the `+` remains visible and the frame disappears unless you're inspecting the object.

The square marker uses the same colors as for other objects, while the icon stays white. During **Select in world**, click the `+` or inside the frame to make the object a candidate. The surrounding icon doesn't select it. **Focus** moves the camera to the pivot, where the gizmo also appears. The helper marker moves with the object during a drag and after the drag, **Undo**, or **Redo**.

Helper markers appear only while you edit. Scene Patcher saves changes to the object without saving its marker.

## Select objects in a group

Scene Patcher groups objects under a shared top scene object or by a relationship that the game defines.

- A grade-crossing setup lists its controller, masts, bell, and crossing pads. Each mast's row covers the light and its attached gate. To see the detection spans, use the controller's **Connections** tab.
- An unprotected crossing groups its crossbucks and crossing pads. Beyond 125 meters, the crossing has one group marker. Each crossbuck keeps its own group row and edits.
- A group such as Bryson Coal Dealer includes its top scene object and the inventory objects beneath it. Those objects can include parts and objects of other families, such as a station building's signs.
- A rail bridge construction groups the construction controller with the objects it shows and hides. `Ela Bridge Scenery` controls the steel and abutments of `Ela Bridge`. Bryson `Bridge 1` and `Almond Bridge` carry the controller on the top scene object and have steel and abutments as parts. A plate girder bridge has no controller and appears on its own.
- An industry storage display groups the piles or log pond that show the industry's storage. Nearby industry props are separate. At `Andrews Snowbird Paper`, `Sylva Paperboard`, and `Connelly`, the top scene object holds the piles as parts, even where two storages fill the piles, as at Connelly. `Whittier Log Pond` has the lake surface and log pond as parts. The log pond frame covers the area where the game lays out logs, as with a pile.

If an object only contains other groups, the outliner lists those groups separately. For example, each of Bryson Yard's 13 lamp posts has its own group. Proximity alone never joins objects. Whistle signs stay separate at every distance.

Each listed object keeps its own outliner row and edits, even when it shares a world marking with its group.

### Select at different distances

Distance is measured from the camera to the bounds of the group's visible objects.

At 125 meters or less, each selectable object has its own square marker and frame. A group with parts shows markers for its parts. To inspect the group, click **Select group** on a part's **Object** tab or select the group's outliner row. For a grade-crossing setup, choose a mast, the bell, or a pad to reach the controller. For an unprotected crossing, choose a crossbuck or pad. The **Part of** line names the crossing.

Beyond 125 meters, a group has one marker and one frame around its visible objects. The marker contains a small hollow square. The frame turns with the top scene object or aligns with the first pad at a crossing. It meets the ground like other frames, except at crossings. The marker stays at the center as you zoom or turn the camera. Beyond 500 meters, the frame disappears. A setup with one inventory object shows that object's marker.

Beyond 125 meters, click the group's marker or frame to open its choice list. The frame turns blue where a click would select the group. If the group itself is selectable, it appears first, followed by its eligible objects. Overlapping markers add their objects to the same list.

When the list contains only the objects from one grade-crossing setup, the footer gives the number of objects from that crossing.

Select a row to show that object with its own blue square marker and frame, then click **Confirm** to inspect it and turn its markings gold. The rest of the group keeps its shared marking. You can navigate with the list open. Opening or using it adds no edit.

When replacing a target, the group's choice list offers only the objects eligible for that replacement.

### Find a group in the outliner

Find groups under Stations, Platform, Loading docks, Lights, Signs, Grade crossing, Bridge, Storage display, Water, Industry props, Trackside props, Other props, and Unclassified. Some categories also have kinds. Stations has Depots and Flag stops. Lights has Lamp posts and Spotlights. Bridge has Rail bridges and Road bridges. Grade crossing has Crossings with signals and Crossings without signals. Signs has Location signs, Station signs, Speed signs, Yard limit signs, CTC signs, Whistle signs, Text signs, Painted signs, Other signs, and Mileposts.

Scene Patcher assigns the category from the object and its location. For example, Industry props contains objects within 15 meters of a loading or unloading track. Loading docks contains low docks at those tracks. Trackside props contains other objects within 10 meters of a track or at a repair track. Objects farther away can be under Other props. A sign's kind can come from its text or, when it has none, from its name. Objects with no matching category appear under Unclassified. See [road bridges](moving-scene-objects.md#road-bridges) for bridges under `World/Roads`. A bridge such as `Ela Bridge` and its separate controller `Ela Bridge Scenery` have their own Rail bridges rows.

In **By category**, find the group under its category. In **By place**, find the place first, then the category. Parts within the group range appear beneath the group. A separate part outside the range has its own row in the same category, as does a mod object made from it. See [move a group in the native map editor](moving-scene-objects.md#move-a-group-in-the-native-map-editor). If a search or filter matches only a part, Scene Patcher dims its group row. A group with no supported edit appears in its category marked `inspection only`.

On a part's **Object** tab, **Part of** names the group. Click **Select group** to inspect it.

## Confirm a target for an edit

On the inspected object's **Connections** tab, click **Object**, **Segment**, or **Node**. To select crossing coverage, open a circuit or detection addition and click **Pick circuit route**. After you confirm a segment, Scene Patcher opens the choice for the next one until you click **Finish route** or **Cancel**. The compact window shows **Finish route** in the **Cancel** slot. The object you're editing keeps its gold frame.

Click a track segment or a node marking in the world. **World choice** in the footer shows the blue candidate and its choice list number, if it has one. Click **Details** to check the segment and endpoint IDs or the node ID and map position.

Hover over a track to see a ribbon along its curve. The ribbon covers the rails and ties and stays wide enough to select at a distance. A click on a shared endpoint or overlapping ribbons opens a choice of matching tracks.

During a world choice, visible candidates of that type have a `+` marker even when you aren't pointing at them. Track markers appear within 500 meters. For a track location, you can select a different point on the same segment. A crossing role's choice excludes its current starting segment.

Green marks the track an object is bound to, the segments a crossing covers, or the track an object follows. **Connections** shows the current binding from the map or the scene patch file. A confirmed target temporarily hides that marking.

Replacement choices, snaps, and following placements use the same markings and lists. Click **Confirm** to mark the target in green and keep it for the edit. To inspect an object in its own right, use **Select in world**.

Click **Focus** in the footer to check the selected location. You can navigate the world and inspect other outliner rows while the pending choice remains attached to the object you started from.

Click **Confirm** to record the candidate's identity in the loaded map context. While you inspect the object the choice belongs to, **World choice** shows `Confirmed choice: …` in green. Selecting another outliner row clears the confirmation, even if the row represents the same object. **Select in world** opens an inspection without this confirmation line.

If the candidate is missing, ambiguous, or has changed, check the scene and select it again. If the inspected object or map context has changed, cancel the choice and start again.

### Resolve an ambiguous identity

Scene Patcher uses the object's scene, path, component, and any key supplied for a shared path. If these still identify more than one object, the patcher refuses confirmation for an edit and names the shared identity. Choose a uniquely identified object. Replacement choices leave out objects whose identity is ambiguous.

You can still inspect an ambiguous object with **Select in world**. **Supported edits** explains the refusal. If confirmation fails, check the footer for the reason. With **Debug logging** on, the Player log records refusals and confirmed choices.

To end a pending choice, click **Cancel** in the footer. A choice records the target for an edit. The edit changes the scene or file when you apply it. See the [v1 scene patch file reference](scene-patch-file-v1.md) for the supported fields.

## Apply the edit

Confirm or cancel any pending choice before applying a placement or activity edit. Use the native **Undo**, **Redo**, and **Save** controls with completed edits. See [edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md).

To move an object onto a track once, choose **Track** or **Node** in **Snap** mode on the **Placement** tab. Click **Confirm** to prepare the move, then click **Apply**. See [snap an object's position to a track](snapping-to-track.md).

During an edit on the **Placement** or **Connections** tab, Scene Patcher pauses world clicks in the native map editor, including right-click. You can still turn and pan the camera with the right and middle mouse buttons and use world choices and gizmos.

Native world clicks resume when you finish the action with **Apply**, **Discard**, **Start**, **Set**, **Confirm**, or **Cancel**, as appropriate. Clicking **Read** or leaving a **Numeric** field without a change also ends the action. In **Gizmo** mode, switch mode or tab, clear the inspection, or close the window.
