<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Duplicate a scene object

Use **Duplicate** to create a mod object without changing its source. For example, add a station building for a new station, a speed sign or milepost for a siding, or a crossing with signals for a new road.

## Before you start

- In the native map editor, select the mod to edit and open **Scene Patcher**.
- Inspect the source object and open its **Object** tab. For a crossing with signals, inspect the controller.

For a crossing without signals, select the crossing's own outliner row and open its **Object** tab.

You can duplicate a whole group or one part. You can also duplicate station map icons, location signs, road and rail bridges, Generic track markers, mileposts, crossing masts and pads, and spawn points. Check **Supported edits** on the **Object** tab or the **Duplicate** tooltip if the action is unavailable.

| Object | Reason |
| --- | --- |
| Starter placement marker | New-game setups read their own markers. None would read the mod object, so Scene Patcher couldn't find it again to save or edit it. |
| Bridge construction scenery | Both controllers would show and hide the same objects. The objects could stop matching the state of their construction segments. |
| Crossing bell | Scene Patcher can't save or apply a crossing bell as a mod object. |
| Inspection-only object or object with no available edits | Check **Supported edits** for the reason. |
| Group with Generic track markers, mileposts, or crossing pad markers | The new group would reuse the original marker IDs. The game registers each ID only once, so the new markers would replace the original registrations. |
| Group or crossing containing an object that Scene Patcher can't duplicate | The same restriction applies, for example when it contains a starter placement marker. |

## Duplicate and place the object

1. Click **Duplicate**.

   A blank object window opens with the source object's name, an **Object** tab, and **Place** and **Cancel**. The mod object gets an outliner row and a scene patch file entry when you place it.

1. Move the camera to the new location. You can still use the native map editor. To use other Scene Patcher controls, including **Select in world**, place the object or click **Cancel**.

1. Click **Place**. A preview of the object follows the pointer over the ground, with the label **Left-click to place**. It disappears when you move the pointer over the window or away from the ground.

   For a crossing, point at the track where the road should cross it. The preview puts the source's pad nearest the crossing's placement point onto the nearest track within 25 meters of the pointer, and turns the crossing with that track. The crossing keeps the angle that the source has to its own track. Move the pointer along the track to choose where the road crosses. The preview leaves out the whistle signs. If a pad has no track within 25 meters, Scene Patcher refuses placement. If several pads land on the same track, Scene Patcher keeps the pad nearest the crossing's placement point enabled and disables the others. One Undo removes the crossing with its disabled pads. To use another pad, select it and click **Enable** on the **Object** tab. Then select the pad it replaces and click **Disable**.

   For a station map icon, the preview shows the map's icon.

1. Left-click the ground to place the mod object where the preview stands. A crossing keeps the position and turn of its preview. Every other mod object keeps the source object's rotation.

   For a crossing mast, see [Duplicate a crossing mast](#duplicate-a-crossing-mast).

   To leave placement without adding the mod object, click **Release** or press <kbd>Esc</kbd>. The preview disappears and **Place** and **Cancel** return.

After placement, the window opens the mod object's **Placement** tab so you can adjust it, and the message area shows "Mod object placed. Click Save when you're done." The outliner uses its new place and the source object's category and kind. It uses the new place name and counts the map's own objects of that kind before it numbers the mod object. For example, duplicating Alarka Jct Station at Nantahala gives `Nantahala Station (2)`, because Nantahala already has one station building. A duplicated spawn point shows its teleport name if it has one. **Origin** shows **Mod** for the mod object and **Map** for the source.

To abandon an unplaced mod object and return to the source, click **Cancel**. Closing **Scene Patcher** or reloading the map also cancels it.

If you select another outliner row during Duplicate, click **Cancel Duplicate** to inspect that object or **Keep duplicating** to return to the blank object window.

### Duplicate a crossing mast

Scene Patcher connects the mast to the nearest crossing controller within 100 meters. If none are in range, move closer to a controller. If several in range are within one centimeter of the nearest distance, select the numbered controller you want and click **Place**.

The controller runs the mast's lights and any gate with the rest of the crossing. To move it later, see [edit an existing crossing mast](moving-crossing-equipment.md).

## Finish the mod object

See [Mod objects](scene-patch-file-v1.md#mod-objects) for what each mod object contains.

A duplicated Generic track marker, milepost, or crossing pad gets an unused marker ID such as `SP_Mk3x9qa`. A crossing gets one for each pad. The IDs follow the same rules as **Generate** for a [replacement ID](repairing-duplicate-marker-ids.md) and use your ID prefix once you [choose one](repairing-duplicate-marker-ids.md#use-your-own-id-prefix).

- **Generic track marker or milepost.** The **Connections** tab shows the nearest track within 25 meters if the game bound the marker to one. If it found none, the marker has no binding, which isn't a problem. You can set one on **Connections**. **Clear binding** is unavailable because the mod object has no earlier binding. To remove the binding, click **Detach**. To change the marker ID, click **Set replacement ID**. A mod object needs its own marker ID, so **Clear replacement ID** is unavailable.
- **Crossing with signals.** Placement binds each pad to nearby track. To change a binding, use that pad's **Connections** tab. See [rebind a crossing pad](rebinding-crossing-pads.md).

  Until you add detection, trains can't trigger the crossing and the outliner lists its controller under **Problems**. On the controller's **Connections** tab, click **Add detection**, enter a unique ID, and pick the start and the end of the circuit route. To change detection later, select the addition and click **Edit detection addition**. See [add crossing detection](adding-crossing-detection.md).

  Edit the controller to move or rotate the masts and bell together. Each pad keeps its placement along its track. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup). You can also move an individual mast or bell.
- **Crossing without signals.** Placement binds each pad to nearby track. Scene Patcher refuses placement if a pad has no track nearby.

  To [move the whole crossing](moving-scene-objects.md#move-a-crossing-as-a-whole), select its outliner row. You can also move each crossbuck separately. Where crossings share a name, like the three below Old River Rd, make sure you select the row for the crossing you want to duplicate.
- **Crossing pad.** The mod object follows the curve of its bound track. Scene Patcher refuses placement if there is no track nearby. To change the binding, open the pad's **Connections** tab.
- **Rail bridge.** Lay track over the bridge in the native map editor.
- **Station map icon.** The icon has no station link. Create the station in the native map editor.
- **Spawn point.** To give players a shorter name for teleporting, enter a **Teleport name** on the **Object** tab and click **Set**. The name can't contain a slash (`/`). In the console, type `/tp` and the name. Use quotation marks for names with spaces, as in `/tp "Bryson Yard"`. To return to using the full object name, clear the field and click **Set**. Scene Patcher gives duplicated spawn points the lowest starting priority.

## Edit or remove a mod object

You can move, rotate, enable, or disable a mod object if its family supports the edit. A moved spawn point keeps its teleport name. If you duplicate a mod object, both use the same original source. Editing a mod object or its group keeps its category and kind.

To remove a mod object and the edits to its parts, inspect the object and click **Remove modification**. For a crossing without signals, select the crossing's own row first. If another modification names the mod object or one of those part edits in `dependsOn`, Scene Patcher refuses the removal, changes nothing, and names that modification. Change or remove it first. **Remove all** removes every modification together, so it isn't refused for this reason.

Placement adds one native history step. **Undo** removes the mod object. **Redo** places it again. A mast reconnects to its recorded controller on Redo and reload.

Undo and Redo remove only the part edits that belong to the history step. **Remove modification** takes every part edit that is in the file when you click it, including part edits that an earlier import added. **Undo** puts them back and **Redo** removes them again. A part edit that an import adds or changes later doesn't belong to the step. This includes an import that changes a part edit after **Undo** put it back. While such a part edit is in the file, Undo or Redo can't remove the mod object. Scene Patcher refuses the step before it changes anything and names the part edit that still targets a part of the mod object. To continue, remove that part edit from the scene patch file, import the file, and click **Undo** or **Redo** again. Removing the mod object's ID from the part edit's `dependsOn` isn't enough.

Click **Save** to write the modification. Its `source` names the original scene object. See [Mod objects](scene-patch-file-v1.md#mod-objects) for the saved format and how Scene Patcher rebuilds mod objects when the map loads.

## If something goes wrong

- If clicking places nothing, check the message in the blank object window. If the pointer is off the ground, move it over the ground and left-click.
- If a mod object is missing after a load, check **Log** for the modification and the reason it failed. Most mod objects need the source object or an identical one in the loaded map. See [Mod objects](scene-patch-file-v1.md#mod-objects) for source selection and the fallback for spawn points.
- If a crossing pad's saved location names a missing or ambiguous segment or lies past the end of the segment, the mod object loads without that pad's road surface, and **Problems** lists the pad. Bind the pad to other track on its **Connections** tab.
