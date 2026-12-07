<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Duplicate a scene object

Use **Duplicate** to make a mod object from a supported scene object. Click the ground to place the mod object. The original stays as it is. For example, you can add a station building for a new station, a speed sign or milepost for a new siding, or a crossing with signals for a new road. You can also duplicate station map icons, location signs, bridges, whistle signs, and spawn points that players can teleport to.

## Before you start

- Open the native map editor and the Scene Patcher window, then choose the mod to edit.
- Inspect the object you want to duplicate to find **Duplicate** on the **Object** tab. For a crossing with signals, select its controller.

A crossing without signals has no controller. Select the crossing's row in the outliner: this inspects its crossing object, and **Duplicate** is on its **Object** tab.

You can duplicate an entire group, such as a station building with its parts, or just one part. Other supported objects include station map icons, location signs, road and rail bridges, Generic track markers, mileposts, crossing masts, crossing pads, and spawn points. If you can't duplicate an object, **Supported edits** on the **Object** tab lists **Duplicate** as unavailable with the reason, and so does the tooltip of **Duplicate**.

| Object | Reason |
| --- | --- |
| Starter placement marker | A copy would be a starter placement marker that no new-game setup reads. The patcher can't find such a marker again, so it couldn't save or edit the copy. |
| Bridge construction scenery | A copy would be a second construction controller for the same objects. Both would show and hide them, so they could stop following the construction state of their construction segments. |
| Crossing bell | Scene Patcher has no saved form for a copy of a crossing bell, so it couldn't save or apply the copy. |
| Inspection-only object, or an object that Scene Patcher can't edit | The reason the object can't be edited. |
| Group that contains Generic track markers, mileposts, or crossing pad markers | A copy would repeat the marker IDs of the track markers it contains. The game registers a marker ID only once, so the copies would take the original markers' place on the track. |
| Group or crossing that contains another object Scene Patcher can't copy | The risk for that object, such as the starter placement marker reason above. |

## Duplicate and place the object

1. Click **Duplicate**.

   A blank object window opens with the source object's name in the title. It shows only the **Object** tab, with **Place** and **Cancel**. The outliner and scene patch file have no entry for the mod object yet.

1. Move the camera to the new location as usual. You can still use the native map editor. Other Scene Patcher controls, including **Select in world**, are unavailable until you place the object or click **Cancel**.

1. Click **Place**. A ghost of the object follows the pointer over the ground. The pointer shows **Left-click to place**. The ghost disappears when you move the pointer over the Scene Patcher window or away from the ground.

   For a crossing, the ghost shows the pads and leaves out the whistle signs. The pointer moves the crossing's placement point, which may be away from its visible parts. Line up each pad in the ghost with its destination track. If the game finds no track near a pad, Scene Patcher refuses placement.

   For a station map icon, the ghost shows the map's icon.

1. Left-click the ground to place the object at the ghost's position. The mod object keeps the source object's rotation.

   For a crossing mast, see [Duplicate a crossing mast](#duplicate-a-crossing-mast).

   To stop placing without adding the object, click **Release** or press <kbd>Esc</kbd>. The ghost disappears and the blank object window shows **Place** and **Cancel** again.

After placement, the window shows all four tabs for the mod object and opens its **Placement** tab, so you can adjust where it stands. The outliner lists it under its new location, with the category and kind of its source object. Scene Patcher uses the source object's name with the new place name and adds a number. It counts the map's own objects of the same kind at that location first. For example, Nantahala already has one station building. If you duplicate Alarka Jct Station there, it appears as `Nantahala Station (2)`. A duplicated spawn point with a teleport name shows that name. The mod object's **Origin** is **Mod**. The source scene object's **Origin** is **Map**.

To stop duplicating without adding an object, click **Cancel**. The window returns to the source object. Closing the Scene Patcher window or reloading the map also stops the operation.

If you select another object in the outliner before placing the mod object, Scene Patcher asks whether to cancel. Click **Cancel Duplicate** to inspect the selected object and discard the unplaced mod object. Click **Keep duplicating** to return to the blank object window.

### Duplicate a crossing mast

When you place a crossing mast, Scene Patcher connects it to the nearest crossing controller within 100 meters. If no controller is within range, choose a point closer to a controller. If several controllers within range are no more than one centimeter farther away than the nearest one, click the numbered choice for your controller, then click **Place**.

That controller runs the mast's lights and any gate, so the mast signals with that crossing. To move the mast after placement, edit it as an [existing crossing mast](moving-crossing-equipment.md).

## Finish the mod object

Some mod objects need another step before they work in the game. See [Mod objects](scene-patch-file-v1.md#mod-objects) for what each mod object contains.

A duplicated Generic track marker, milepost, or crossing pad gets a new, unused marker ID, such as `SP_Mk3x9qa`. A duplicated crossing gets one for each of its pads. These IDs work like the ones **Generate** creates for a [replacement ID](repairing-duplicate-marker-ids.md), and they start with your own ID prefix once you [choose one](repairing-duplicate-marker-ids.md#use-your-own-id-prefix).

- **Generic track marker or milepost.** The game binds the mod object to the nearest track within 25 meters of where you placed it. The **Connections** tab shows the track. If there's no track within 25 meters, the mod object appears under **Problems** in the outliner. Set the binding on the **Connections** tab. To change the marker ID, click **Set replacement ID** on the same tab. **Clear replacement ID** is unavailable because the mod object always has its own marker ID.
- **Crossing with signals.** Each pad binds to nearby track when you place the crossing. To change a pad's binding later, use its **Connections** tab. See [Rebind a crossing pad](rebinding-crossing-pads.md).

  Trains can't trigger the crossing until you add detection. Until then, the controller appears under **Problems**. On the controller's **Connections** tab, click **Add detection**, enter a unique ID, and select the tracks. To change detection later, select the addition and click **Edit detection addition**. See [Add crossing detection](adding-crossing-detection.md).

  To move or rotate the crossing later, edit its controller. The masts and bell move together, and the pads stay in place. See [Move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup). You can also move a mast or bell on its own, as at any crossing.
- **Crossing without signals.** Each pad binds to nearby track when you place the crossing. If the game finds no track near a pad, Scene Patcher refuses placement.

  The crossing stays where you placed it until you move it. To [move the whole crossing](moving-scene-objects.md#move-a-crossing-as-a-whole), select its row in the outliner. You can also move each crossbuck as you would any other object. If several crossings share a name, like the three below Old River Rd, Scene Patcher duplicates the one you selected.
- **Crossing pad.** When you place the pad, it binds to nearby track and follows its curve. If the game finds no track nearby, Scene Patcher refuses placement. To change the binding later, use the pad's **Connections** tab.
- **Rail bridge.** Lay track over the bridge in the native map editor.
- **Station map icon.** The icon isn't linked to a station. To add a station, create it in the native map editor.
- **Spawn point.** Without a teleport name, players have to type the full object name. Give the spawn point a shorter name they can use. On the **Object** tab, enter a name in **Teleport name** and click **Set**. The name can't contain a slash (`/`). Players teleport there by typing `/tp` followed by the name in the console. Put quotation marks around names with spaces, for example `/tp "Bryson Yard"`. To remove the name, clear the field and click **Set**. A new game never starts at a duplicated spawn point.

## Edit or remove a mod object

You can move, rotate, enable, or disable a mod object if its family supports that edit. Moving a duplicated spawn point keeps its teleport name. You can also duplicate a mod object. Scene Patcher uses the same original scene object for both mod objects. No edit changes the category or kind of a mod object or of the group that holds it.

To remove a mod object, inspect it and click **Remove modification**. This removes the object and edits made to its parts. For a crossing without signals, select the crossing's row in the outliner and click **Remove modification**.

Placing a mod object adds one step to the native map editor's history. Undo removes the mod object, and Redo places it again. On Redo and on reload, a duplicated mast reconnects to the controller recorded when you first placed it.

Click **Save** to write the mod object's modification. The modification names the original scene object as its `source`. See [Mod objects](scene-patch-file-v1.md#mod-objects) for the saved format and how Scene Patcher rebuilds the mod object each time the map loads.

## If something goes wrong

- **The click places nothing.** Check the message in the blank object window. If there's no ground under the pointer, move the pointer over the ground and left-click.
- **The mod object is missing after a load.** Check **Log** for the modification and why it failed. Most mod objects need the source object or an identical one in the loaded map. See [Mod objects](scene-patch-file-v1.md#mod-objects) for how Scene Patcher chooses a source, including the fallback for spawn points.
