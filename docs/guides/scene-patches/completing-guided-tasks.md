<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Complete an edit with a guided task

In the native map editor, open **Scene Patcher**, inspect the object, and click **Guided**. Use a guided task to move or rotate the object, snap it to track, change its activity or binding, set a replacement ID, or edit the starting location or wreck setting for a car cut. Check a task's tooltip if it is unavailable.

You can also start a repair from the **Object** tab when it lists a problem.

- For a track binding problem, click **Repair with guided task**. While Scene Patcher checks the scene, the inspector stays open and the footer shows progress. The task then opens at **Values**. If it can't start, check the footer for the reason.
- For a duplicate marker ID on a Generic track marker, click **Repair duplicate marker ID**. To repair it in the inspector, click **Set replacement ID on the Connections tab**.
- For a missing construction segment at a rail bridge, click **Repair construction segments** and set the segments on the **Connections** tab.

1. In **Target**, select a task. It starts with the inspected object's values and keeps that object as the target until you finish or cancel.
2. In **Values**, enter the changes for your task.
   - To snap, click **Track** or **Node** in the footer. Select the track or node in the world and click **Confirm**.
   - For a binding or starter placement, enter the segment, end, and distance. To fill in the values from the world, click **Segment** in the footer, select a track, click **Confirm**, and then click **Picked**.
   - For a replacement ID, click **Generate** or enter an ID that no marker or segment uses.
   - For **Start derailed**, click **Yes** or **No**. Choose the setting the cut has without this mod to remove the mod value.
3. Click **Next**. In **Review**, compare the inspected values with your draft and check the settings the task keeps. To change the target while **Values** or **Review** is open, finish or cancel the task first.
4. In the footer, click **Apply**. The task runs the same checks as the edit in **Inspector** mode. For starter placement, Scene Patcher checks how the car cuts in the setup fit on the track. For a crossing pad, a binding edit rebuilds the pad along the track at the new location.
5. After the edit, click **Back to inspector** to inspect the same object, or **Another guided task** to return to the list. Use the native **Undo**, **Redo**, and **Save** controls as for an inspector edit. The **Apply** step shows whether you completed or undid the edit.

For numeric placement, activity, binding, or **Start derailed**, **Apply** stays unavailable while the draft matches the inspected values.

## Go back or cancel

In **Review**, click **Back** to return to **Values** and keep your draft, or click **Target** to discard it and return to the task list. In **Values**, **Back** also discards the draft and returns to the list.

To discard an unfinished task, click **Inspector** or close the window. **Inspector** returns you to the tab you were using.

While **Values** or **Review** is open, click **Clear** or select the target object's row to cancel a pending world choice. This keeps the target and draft. These actions require a pending choice.

With the pointer over the window, press <kbd>Esc</kbd> to close the choice list if it's open. Press it again to cancel the next active drag, world choice, gizmo, or snap. To end the task, click **Inspector**.

## Recover from a refused or failed edit

If the target is stale or Scene Patcher refuses or fails to complete the edit, the task stays in **Review**. Check the footer for the reason.

- For a stale target, click **Target**, click **Refresh**, inspect the object again, and restart the task.
- For a refusal, click **Back** to correct the values or click **Target** to restart.
- For incomplete cleanup, click **Inspector**, then click **Recheck** before you try again. **Refresh** only reads the scene.

Open **Session details** for scene patch file recovery options.

For operation-specific rules, see [numeric placement and native history](editing-placement-in-the-map-editor.md), [snapping](snapping-to-track.md), [track binding](repairing-track-bindings.md), [replacement ID](repairing-duplicate-marker-ids.md), and [starter placement](placing-starter-markers.md).
