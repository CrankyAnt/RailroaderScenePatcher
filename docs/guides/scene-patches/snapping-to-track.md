<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Snap an object's position to a track

**Snap** moves an object once. You can use it when the **Object** tab lists **Move** under **Supported edits**. In the native map editor, open **Scene Patcher**, click **Refresh**, inspect the object, and check its placement and bindings. On the **Placement** tab, click **Snap**.

1. Click **Track** to choose a segment, or click **Node** to choose an endpoint. In the world, click the track ribbon or node marking.
2. Check the candidate's ID. A segment also shows the IDs of both endpoints. A node shows its map position. If candidates overlap, choose one in **Session details**. On the **Placement** tab, **Target** shows the candidate and **Next** tells you what to do. To bring the candidate into view, click **Focus** in the footer.
3. In the footer, click **Confirm**. On the **Placement** tab, check the selection under **Target** and the proposed map position under **Position**. The object stays where it is until you apply the snap.
4. Click **Apply**. Scene Patcher moves the object to the closest point on the selected segment, including its ends, or to the exact position of the selected node. The snap adds no sideways or vertical offset and keeps the object's rotation, activity, and logical binding.
5. To reverse or reapply the move, click the native **Undo** or **Redo** button. To write the move to your mod, click the native **Save** button. Reload the world if you need to check the saved result. Reloading ends the native Undo/Redo history.

To cancel a choice, click **Cancel** in the footer before you confirm, or click **Discard** on the tab after you confirm. Changing placement modes, closing the window, refreshing the inventory, or inspecting another object also clears a prepared snap.

Starting **Move** or **Rotate** in **Gizmo** mode clears a prepared snap. Starting world selection cancels an active gizmo and restores its starting placement. Finish or cancel the gizmo before using snap or numeric placement. See [move and rotate with a transform gizmo](using-transform-gizmos.md).

Before a snap, Scene Patcher rechecks the object, the map context, and the selected track or node and its geometry. If the selection is missing, ambiguous, or has changed, it refuses the snap. Correct the cause, inspect the object again, and make a new selection. If the move fails, Scene Patcher attempts to restore the previous placement. If it can't verify the restoration, it blocks further edits until **Recheck** succeeds or you reload.

Save records the position as [`placement.mode = "fixed"`](scene-patch-file-v1.md) and discards the track selection. Later track edits leave the object at the saved position. To keep it at the same position relative to the track, use a [following placement](following-track.md). Snapping a track marker keeps both its stored track location and its named location. To edit those, see [repair, replace, or detach a track-marker binding](repairing-track-bindings.md).

Moving a location sign can regenerate terrain output. See [move a location sign with its terrain effects](moving-location-signs.md). For collision and separate scenery on bridges, see [move or disable a bridge with its collision](placing-bridges.md).
