<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable an existing crossing mast or bell

Move, rotate, or change the activity of a mast or bell at an existing crossing. The crossing controller still operates the equipment after the edit. To move or rotate the masts and bell together, or make them follow a track together, edit the crossing controller.

To add a mast, [duplicate an existing crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast). To choose the crossing's bell sound, use the controller's **Connections** tab.

For Save, Undo, and Redo in the native map editor, see [Edit and save fixed placement](editing-placement-in-the-map-editor.md). For the JSON fields, see [Scene patch file v1](scene-patch-file-v1.md#existing-crossing-mast-and-bell).

## Find the mast or bell

In the native map editor, open **Scene Patcher** and click **Refresh** in the command band.

- Under **Grade crossing**, select the mast by its name and crossing, such as `Signal 1 at Bryson Everett`. The row covers the light object and its gate. In the scene, the light object can have a path such as `Grade Crossing - Bryson Everett/Signal 1/Signal 1`. The **Connections** tab lists the lights and gates, which key operates each, and their crossing controller.
- Select the bell in its own row under **Grade crossing**, such as `Crossing Bell at Bryson Everett`.
- To see or edit the detection spans, open the crossing controller's **Connections** tab. The spans lie on their stored track locations and have no rows or world markers of their own. See [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md).

On the **Object** tab, check **Supported edits** for the available edits and the reason for each unavailable one. Scene Patcher lists the reason if the mast or bell doesn't match a supported pattern. See [refusal reasons](#refusal-reasons).

## Move, rotate, or follow a mast or bell

1. Select the mast or bell in the outliner, or click **Select in world** and select it in the world.
2. On the **Placement** tab, choose a mode.

   - Click **Numeric** and enter map coordinates for position or degrees for rotation. Click **Apply**.
   - Click **Gizmo** and drag the native Map Editor's Move or Rotate gizmo in the world.
   - Click **Snap** to [move the mast or bell onto a selected track or endpoint once](snapping-to-track.md).
   - Click **Follow** to [make it follow a track or endpoint](following-track.md).
3. Check the result in the world. The tab's fields show the physical placement set by the scene patch.

Moving or rotating a mast moves the light and gate together. The controller and the rest of the equipment stay in place. The controller still operates the mast's lights and gate.

A mast or bell with its own following placement stays on its track when you move the rest of the grade-crossing setup.

A bell's sound has no direction. You can rotate the bell directly or have **Snap** rotate it as it moves it, without changing how it sounds.

## Move or rotate the whole grade-crossing setup

To move a crossing's masts and bell together, move the setup through its crossing controller.

1. Select the crossing controller in the outliner, or click **Select in world** and select it in the world.
2. On the **Placement** tab, use **Numeric**, **Gizmo**, **Snap**, or **Follow** as you would for a mast. To make the setup move with its track, use [**Follow**](following-track.md).
3. Check the result in the world.

Masts and bells within the crossing's [group range](moving-scene-objects.md#move-a-group-in-the-native-map-editor) move and rotate with the controller. Each keeps its current placement relative to the controller, including any changes you've made to it. A mast or bell with its own following placement stays on its track. To move a separate part, select its row in the outliner.

The **Placement** tab and gizmo use the center of the parts that move together. The pads are outside that calculation. The crossing's object frame and square marker account for every part listed in the outliner, including its pads. See [what an object frame includes](select-world-targets.md#what-an-object-frame-includes).

These objects stay where they are:

- Crossing pads and whistle signs. To move a pad, [change its track binding](rebinding-crossing-pads.md).
- Detection spans. The crossing still detects the same track. To change detection, [edit crossing coverage](correcting-crossing-coverage.md).
- The road and track, which are native map data.

A crossing added with **Duplicate** moves and rotates the same way. Rebind its pads if it moves to different track.

The crossing's culler moves with the setup. If you move a mast outside that culling sphere, it gets its own sphere.

A crossing controller can't be disabled, so **Disable** stays unavailable on its **Object** tab.

### Culling of a moved mast

The game hides masts when the camera is far from their crossing. If you move a mast outside the crossing's culling sphere, Scene Patcher gives it its own so the game can show it at its new position. The crossing's culler keeps its radius and still shows and hides the other mast. Moving the mast back, undoing the move, or removing the modification returns it to the crossing's culler.

On the **Object** tab, expand **Runtime state** to see the culling state as of the last **Refresh** or edit. It names the object from the crossing's culler list and says if Scene Patcher removed it to give the mast a sphere of its own. It also shows the center and radius of each separate sphere.

The section also lists scene references to objects above the mast, including any that a map feature or progression switches. Switching any of those objects switches the mast too.

## Disable or enable a mast or bell

On the **Object** tab, click **Disable** or **Enable**. Each activity edit leaves the object's placement alone and has its own **Undo** step.

- Disabling a mast switches off its light object, including its lights and gate. The controller keeps operating the rest of the crossing.
- Disabling the bell silences it. The game's bell player drops its sound, so Scene Patcher sets the crossing's bell sound again when you enable the bell.

On each load, Scene Patcher applies `"active": false` to keep the mast disabled as the game's culler shows and hides the crossing. If you omit the value, the mast follows the game's culler.

Click **Clear activity** to restore the activity the mast or bell has without this modification.

## Undo, Redo, removal and reload

Native **Undo** and **Redo** reverse and reapply each completed move, rotation, and Enabled change, including changes to the mast's culling. The **Saved** or **Unsaved** status lamp and the native map editor's **Save** button reflect any outstanding changes.

Click **Remove modification** in the footer to clear this mod's placement and activity changes for the object. Scene Patcher recalculates the placement relative to its parent using the scene and any remaining mod values.

Click **Save** in the Map Editor to write the modification to the edited mod's scene patch file. Scene Patcher reapplies its placement and activity when the world reloads. Applying the same file again leaves those settings in place.

## What the file records

A mast or bell modification can record placement, activity, or both. Fixed placement uses the crossing controller as its reference. Following placement records the track it follows. Both leave the equipment connected to its crossing controller without recording the controller, key, or circuit. See [the existing crossing mast and bell target](scene-patch-file-v1.md#existing-crossing-mast-and-bell).

Scene Patcher records a move of the whole setup in the controller's modification, alongside any coverage or bell sound you've set. See [the crossing target](scene-patch-file-v1.md#crossing).

```json
"move-signal-1": {
  "target": {
    "scene": "BushnellWhittier-MapManager",
    "path": "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett/Signal 1/Signal 1",
    "component": "Track.KeyValueLampMaterialController",
    "structure": "existing-crossing-mast-v1"
  },
  "placement": { "mode": "fixed", "position": [4380.5, 529.1, 5391.0], "rotation": [0, 0.7071068, 0, 0.7071068] },
  "active": true,
  "dependsOn": []
}
```

## Refusal reasons

Masts and bells outside the supported pattern stay in the outliner for inspection. **Numeric** still shows their placement as text. The placement modes, fields, **Enable**, and **Disable** are unavailable. The tooltips give the same reason as **Supported edits**.

Click **Why this equipment cannot be edited** on the **Object** tab to open this section. Scene Patcher refuses a modification to unsupported equipment before changing anything. Other modifications in the file still apply.

A mast must meet all these requirements to match `existing-crossing-mast-v1`.

| Requirement | Why the edit is unavailable |
| --- | --- |
| The object has a crossing lamp component, `Track.KeyValueLampMaterialController`. A gate without a light object remains listed for inspection but cannot be edited. | this gate does not stand on a light object |
| The nearest key-value object above it belongs to a crossing controller. | no crossing controller drives it |
| Each lamp and each gate observes a key that the crossing controller publishes: `lights` or `gates`. | lamp or gate ... observes key ..., which the crossing controller does not publish |
| Every lamp target is inside the mast's hierarchy. | lamp ... targets an object outside the mast |
| No gate is elsewhere under the light object's parent. Such a gate would stay behind when the light object moves. | a gate stands beside this light object |
| The mast contains no second light object, crossing controller, key-value object, detection span, game-object culler, bell player, or rigidbody. | it contains ..., it has its own ..., or there's another light object below it ... |
| No script in its hierarchy is missing. | a script in its hierarchy is missing |
| No track-relative component switches it with a track group. | a track-relative component switches it with a track group |
| No other loaded object shares its hierarchy path. | ... objects share this hierarchy path |

A bell matches `existing-crossing-bell-v1` when it is the bell player created by its crossing controller, the controller is enabled, no script is missing, and no other loaded object shares its path.

A supported mast or bell can still have an unavailable edit. Hover over the disabled control for the reason.

- If the game's culler switches the equipment itself by camera distance, **Enable** and **Disable** are unavailable because the culler would override the edit. At Bryson Everett on the base-game map in Railroader 0.6.3, the culler lists each mast's parent, so you can change the mast's activity. **Runtime state** on the **Object** tab shows what the culler lists for the selected mast.
- If the game build lacks what Scene Patcher needs to restore a bell's sound, **Disable** and **Enable** are unavailable, because a disabled bell couldn't be turned back on. Check the tooltip for what the build lacks.
- If a progression controller or map feature switches a mast or bell, **Disable** is unavailable when Scene Patcher can't keep it off. This can happen when the patcher can't share control of its activity on the current load or the game's functions for that switch are unavailable. The tooltip explains the cause. The patcher refuses a modification that disables such equipment before changing anything and applies other modifications from that file. No base-game crossing has such a mast or bell in Railroader 0.6.3.

## Multiplayer, later joins and reconnects

Each player's game moves or disables the mast or bell in its own world. When a player joins later or reconnects and loads the map again, Scene Patcher applies each modification once in that world and sets up culling for any moved mast. If a modification fails in one player's game, that game reports it and the other players keep their changes. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

The patcher's automated tests and the Railroader 0.6.3 code cover this behavior. It remains untested in a multiplayer session.

## Limits

- A crossing controller creates its bell each time it turns on. If the game switches the controller off and back on during a session, the new bell appears at the controller and stays enabled until the next world load reapplies the scene patch file.
- Moving a mast on its own leaves the controller, road, crossing pads, and detection spans in place.
- Moving the setup leaves the crossing pad objects in place. On reload, Scene Patcher builds a crossing added with **Duplicate** at its saved placement, with the pad objects around it. The game builds each bound pad's road surface along its track binding in either case.
- Scene Patcher sizes a moved mast's culling sphere around the mast and the gate arm's position at the start of the move. The arm can swing beyond that sphere.
- Scene Patcher leaves equipment that follows a track group outside the supported mast pattern. The Railroader 0.6.3 base-game map has no mast or bell that follows a track group.
