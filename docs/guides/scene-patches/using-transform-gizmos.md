<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move and rotate with a transform gizmo

Use **Gizmo** on the **Placement** tab when **Supported edits** on the **Object** tab lists **Move**. To move a crossing pad, use its own gizmo on the **Connections** tab. See [rebind crossing pads](rebinding-crossing-pads.md).

1. Click **Refresh** and inspect the object, or select the object in the world and click **Confirm**. To bring it into view, click **Focus** in the command band.
2. On the **Placement** tab, click **Gizmo** to show the Move gizmo on the object. Click **Rotate** to show the rotation rings or **Move** to show the move handles. The six read-only position and rotation fields update as you drag.
3. Drag an axis, plane, or rotation ring. The gizmo uses the object's own axes. To put the object on the ground, hold <kbd>Ctrl</kbd>+<kbd>Shift</kbd> while you drag a move handle, as in the native map editor. The object then follows the height of the ground as you move it. Release the mouse button to commit the drag and add one step to the native Undo/Redo history. The gizmo stays ready for another drag. If you end within 0.01 m and 0.01 degrees of where you started, the message area reports that nothing changed. That drag adds no history step.
4. To reverse or reapply a completed drag, click the native **Undo** or **Redo** button. Refresh the inventory before editing again.
5. Click the native **Save** button. It writes the edited mod's `Data/scene-patches.json`, patcher dependency, and native map data. If a write fails, the editor tells you which writes succeeded and which still need saving.

The scene patch file stores `placement.mode` as `fixed`, with a position and a quaternion rotation. The position uses map coordinates for most objects. For a part, a mast, or a bell that moves with the object above it, the recorded position is where it would stand if that object were at its map placement. An origin shift moves the gizmo's local frame and keeps the saved map position. The gizmo appears at the object's marking even for objects that the game leaves behind when it shifts the origin, such as a marker under `Setups` that no setup uses. Scene Patcher measures the drag from its starting placement in map coordinates. See the [v1 scene patch file reference](scene-patch-file-v1.md).

Moving a track marker keeps its stored track location and its named location. It also keeps any binding already in the modification. To edit a binding, see [repair, replace, or detach a track-marker binding](repairing-track-bindings.md). When a bridge moves, its colliders and culling bounds move with it. Separate track-owned scenery stays in place. A location sign's preview refreshes culling and its ground mask. The game may still be rebuilding [terrain output](moving-location-signs.md) when you finish the drag.

## End a drag or the gizmo

During a drag, press <kbd>Esc</kbd> to restore the starting placement and keep the gizmo open. The canceled drag adds no modification or history step. Using **Save**, **Undo**, or **Redo** cancels an unfinished drag first. Losing focus, the pointer, or the camera also cancels it.

To hide the gizmo, choose another placement mode, tab, or object, click **Clear**, or close the window. Leaving the native map editor also hides it. A world choice, such as choosing a **Track** in **Snap** mode, hides it while the choice is open. It returns when you return to **Gizmo**.

Finish any native field edit or tool action that uses the pointer before starting a Scene Patcher drag. While the gizmo is idle, you can use the native anchor tool. You can also use the native **Box** tool between drags when no edit is open.

After native Undo or Redo, the gizmo moves to the object's current placement. Wait for Scene Patcher to read the object again before you drag. The line under the mode switch shows the status. If **Gizmo**, **Snap**, or **Follow** is unavailable, check its tooltip for the reason.

While the gizmo is visible and no native tool uses the pointer, the station click spot gives no tooltip and won't open the station window. You can still move the camera.

To move a crossing pad, [drag it along its track or change its binding](rebinding-crossing-pads.md#move-the-pad-along-its-track-with-the-gizmo).

Scene Patcher refuses the drag if the object is missing, ambiguous, or has changed. Check the reason, such as a changed position, rotation, or binding. If another action changes the object during a preview, cleanup keeps that change. If Scene Patcher can't verify the restoration, inspect the object again and click **Recheck**. If the check can't verify the object's dependent state, reload the native map editor.

To check the saved placement after a fresh load, reload the native map editor after saving. Reloading ends its Undo/Redo history.
