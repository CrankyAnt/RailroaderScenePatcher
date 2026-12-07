<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move or disable an existing crossing mast or bell

Use the patcher to move, rotate, disable, or enable a mast of an existing crossing, or to move, rotate, disable, or enable its bell. The equipment continues to respond to its crossing controller. You can also move or rotate the whole grade-crossing setup through its crossing controller, or make the setup follow a track. This guide also explains how culling works after you move a mast.

To add a mast, [duplicate an existing crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast). To choose the crossing's bell sound, use the controller's **Connections** tab.

For Save, Undo, and Redo in the native map editor, see [Edit and save fixed placement](editing-placement-in-the-map-editor.md). For the JSON fields, see [Scene patch file v1](scene-patch-file-v1.md#existing-crossing-mast-and-bell).

## Find the mast or bell

In the native map editor, open **Scene Patcher** and click **Refresh** in the command band.

- Each crossing mast has one row under **Grade crossing**, named for the mast and its crossing, such as `Signal 1 at Bryson Everett`. The row represents the mast's light object, for example `Grade Crossing - Bryson Everett/Signal 1/Signal 1`, and includes the gate on a child of that object. The gate has no separate row. The **Connections** tab lists each light and gate, the key each observes, and the crossing controller that drives them.
- The bell that a crossing controller creates has one row under **Grade crossing**, such as `Crossing Bell at Bryson Everett`.
- The crossing's detection spans have no outliner row and no marker in the world. Their track locations determine their position. To see which tracks the crossing detects, or to change them, select the crossing controller and open its **Connections** tab, as described in [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md).

**Supported edits** on the **Object** tab lists the edits you can make under **Available:** and the edits you cannot make under **Unavailable:**, each with its reason. A mast or bell that does not match its supported source pattern has its edits under **Unavailable:**, with the reason. See [refusal reasons](#refusal-reasons).

## Move, rotate, or follow a mast or bell

1. Select the mast or bell in the outliner, or click **Select in world** and select it in the world.
2. On the **Placement** tab, choose a mode:
   - **Numeric**: enter the position in map coordinates. For a mast or a bell, you can also enter the rotation in degrees. Click **Apply**.
   - **Gizmo**: drag the native map editor's Move gizmo in the world or, for a mast or a bell, the Rotate gizmo.
   - **Snap**: move the mast or bell onto a selected track or endpoint in a single edit, as described in [snap an object to a track](snapping-to-track.md).
   - **Follow**: make the mast or bell follow a track or endpoint, as described in [follow a track or endpoint](following-track.md).
3. Check the result in the world. The tab's fields show the physical placement set by the scene patch.

The mast's light and gate move and rotate together. The crossing controller, the other mast, and the bell stay where they are. The mast still observes its crossing controller, which continues to switch its lights and lower its gate.

A mast or bell that follows its track stays on that track when you move its crossing's setup. The controller and the other equipment move around it.

A bell's sound has no direction, so rotating a bell has no audible effect. Whether to rotate a bell is your choice as the modder. **Snap** sets the bell's position and writes a rotation, which has no audible effect either.

## Move or rotate the whole grade-crossing setup

To move a crossing's masts and bell together, move the setup through its crossing controller.

1. Select the crossing controller in the outliner, or click **Select in world** and select it in the world.
2. On the **Placement** tab, choose **Numeric**, **Gizmo**, **Snap**, or **Follow**, as for a mast. With **Follow**, the whole setup moves with its track, as described in [follow a track or endpoint](following-track.md).
3. Check the result in the world.

The masts and bell within the crossing's [group range](moving-scene-objects.md#move-a-group-in-the-native-map-editor) move and rotate with the controller. Each keeps its placement relative to the controller, including any mast or bell you've moved on its own. A mast or bell with its own following placement stays on its track instead. To move a separate part, select its own row in the outliner. The **Placement** tab and the gizmo use the middle of the parts that move together, without the pads, while the crossing's object frame and square marker enclose every part the outliner lists, pads included. See [what an object frame includes](select-world-targets.md#what-an-object-frame-includes).

These objects stay where they are:

- The crossing pads and the whistle signs. Their track bindings set their places. To move a pad, see [rebind a crossing pad and regenerate its geometry](rebinding-crossing-pads.md).
- The detection spans. The crossing still detects trains on the same tracks. To change them, see [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md).

The road and the track are native map data, so they don't move either.

A duplicated crossing moves and rotates the same way. Its pads stay where they are, so rebind them if the track at the new location differs.

The crossing's culler moves with the setup. A mast that you move outside the culler's sphere on its own gets its own culling sphere, as described in the next section.

A crossing controller can't be disabled, so **Disable** stays unavailable on its **Object** tab.

### Culling of a moved mast

The game hides a crossing's masts when the camera is far from the crossing. If you move a mast outside the crossing's culling sphere, the patcher gives the mast its own sphere. This keeps it visible when the camera sees it at its new position. The crossing's culler keeps its radius and continues to hide and show the other mast. Moving the mast back, undoing the move, or removing the modification returns the mast to the crossing's culler.

**Runtime state** on the **Object** tab shows the culling state recorded by the last **Refresh** or edit. It names the object in the crossing's culler list and shows whether that object was removed from the list so the mast could use its own culling sphere. It gives each separate sphere's center and radius.

The section also lists every reference set in the scene that points to an object above the mast, including references in a map feature's or progression's switch list. Switching any of those objects also switches the mast.

## Disable or enable a mast or bell

On the **Object** tab, click **Disable** or **Enable**. Each Enabled change is a separate operation with its own Undo step. It doesn't change physical placement, and a placement edit doesn't change Enabled.

- Disabling a mast switches off its light object, including the lights and gate. The crossing controller keeps running for the rest of the crossing.
- Disabling the bell silences it. The game's bell player discards its sound when disabled, so the patcher configures it with the crossing's bell sound when you enable it again.

The patcher applies an explicit `"active": false` in the scene patch file on every load. The mast stays disabled as the game's culler hides and shows the crossing. Without that value, the mast follows its crossing's culler as before.

**Clear activity** removes this mod's Enabled value. The mast or bell returns to the activity of its effective underlying state.

## Undo, Redo, removal and reload

Native **Undo** and **Redo** reverse and reapply each completed move, rotation, and Enabled change, including changes to the mast's culling. The **Saved** or **Unsaved** status lamp and the native map editor's **Save** button reflect any outstanding changes.

Click **Remove modification** in the footer to remove this mod's physical placement and Enabled value for the object. The patcher recalculates the mast or bell's placement relative to its parent, using the scene and any remaining mod values. It doesn't restore an earlier snapshot.

Clicking the native **Save** button writes the modification to the edited mod's scene patch file. When the world reloads, the patcher reapplies the file's placement and activity. Applying the same file again makes no further change.

## What the file records

A modification of a mast or bell records a placement, an Enabled value, or both. A fixed placement is recorded relative to the crossing controller, as described under [the existing crossing mast and bell target](scene-patch-file-v1.md#existing-crossing-mast-and-bell). A following placement is recorded with its track. The modification records no controller, key, or circuit. The equipment's logical binding to its crossing stays unchanged and is not part of the modification.

When you move the whole setup, Scene Patcher records the placement in the crossing controller's modification. That same modification keeps any crossing coverage or bell sound choice you've already set. See [the crossing target](scene-patch-file-v1.md#crossing).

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

The patcher edits only masts and bells that match their supported source pattern. Other equipment stays in the outliner for inspection. All its placement modes, including **Numeric**, are disabled. Its position and rotation fields are disabled too, as are the **Enable** and **Disable** buttons. **Numeric** still shows physical placement as text. The tooltips show `Unavailable: <reason>`, using the reason in **Supported edits**.

Click **Why this equipment cannot be edited** on the **Object** tab to open this section. A modification targeting unsupported equipment fails before anything changes. The other modifications in the scene patch file still apply.

A mast matches `existing-crossing-mast-v1` when it meets every requirement below:

| Requirement | Reason shown when it fails |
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

An operation can be unavailable even when other edits are supported. Its control stays visible but disabled, with the tooltip `Unavailable: <reason>`:

- **Enable** and **Disable** are unavailable when a culler of the game itself enables and disables the equipment by camera distance. That culler would override a saved Enabled value. This was checked at one base-game map crossing in Railroader 0.6.3, Bryson Everett. Its culler lists each mast's parent, so Enabled is supported for those masts. **Runtime state** on the **Object** tab shows which object the culler lists for the inspected mast.
- **Enable** and **Disable** are unavailable for a bell if the game build lacks the members Scene Patcher needs to reconfigure it when you enable it again. The tooltip names what the game build lacks.
- For a mast or bell that a progression controller or map feature switches, **Disable** is unavailable if the patcher can't keep the mast or bell off. This happens if the patcher can't share control of its activity during this load or if the game's members for that switch are unavailable. The tooltip gives that reason. A scene patch file that disables such a mast or bell fails that modification before changing anything, and the file's other modifications still apply. No base-game crossing has such a mast or bell in Railroader 0.6.3.

## Multiplayer, later joins and reconnects

Each player's game moves or disables the mast or bell in its own world when that world loads. When a player joins later or reconnects, their game loads the map again. The patcher applies each modification once to the equipment in the newly loaded world. A moved mast then has its culling set up again. If a modification fails in one player's game, that game reports it. The failure doesn't affect the other players. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

These statements come from the patcher's automated tests and from the code of Railroader 0.6.3. They have not been tested in a multiplayer session.

## Limits

- A crossing controller creates its bell each time the controller is enabled. If the game switches the controller off and on during a session, the new bell appears at the controller and stays enabled until the next world load reapplies the scene patch file.
- The patcher does not move the crossing controller, the road, the crossing pads, or the detection spans with a mast.
- A whole move leaves each crossing pad object where it is. When the world reloads, the patcher builds a duplicated crossing at its saved placement, so the pad objects of the duplicate stand around that placement again. A bound pad's surface stays on its track either way, because the game generates it along the track binding.
- The patcher sizes a moved mast's culling sphere around the mast and the gate arm's position when it plans the move. The arm can extend beyond that sphere when it swings later.
- No mast or bell in the Railroader 0.6.3 base-game map follows a track group. Equipment that does is outside the mast's supported source pattern.
