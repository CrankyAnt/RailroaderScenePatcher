<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Edit and save fixed placement in the native map editor

In the native map editor, you can move, rotate, disable, or restore supported scene objects and use the native **Save**, **Undo**, and **Redo** controls. For instructions by object, see [groups and their parts](moving-scene-objects.md), [crossings without signals](moving-scene-objects.md#move-a-crossing-as-a-whole), [location signs](moving-location-signs.md), [the Ela bridge](placing-bridges.md), [station map icons](moving-station-map-icons.md), [player spawn points](moving-spawn-points.md), [Generic track markers](repairing-track-bindings.md), [mileposts](repositioning-mileposts.md), [crossing masts, bells, and grade-crossing setups](moving-crossing-equipment.md), and [starter placement markers](placing-starter-markers.md). A crossing pad takes its placement from its track binding. See [rebind crossing pads](rebinding-crossing-pads.md).

For other operations, see the [modder manual](modder-manual.md). To make changes in a text editor, see [Write a scene patch file](writing-scene-patch-files.md).

## Before you start

Open your mod's map definition from the **Editor** menu. Scene Patcher reads and writes `Data/scene-patches.json` and `Info.json` in the edited mod. When needed, Save creates the scene patch file and adds the patcher dependency.

A new scene patch file uses the edited definition's bottom map layer as its scene target map. If there are no layers, it uses the definition itself. When the bottom layer is the base-game map, the scene patch file also applies to a save of that map. Your map-changing script or map patch supplies any native changes there. An existing scene patch file keeps its scene target map. See the [scene patch file reference](scene-patch-file-v1.md#scene-patch-file-fields).

Open **Scene Patcher** and click **Session details**. Under **Editing**, look for the path to the scene patch file. The path is relative to the game folder, such as `SelfMadeMapTest/Data/scene-patches.json`.

If the file is protected, check **Scene patch file** in **Session details** for the reason. Unreadable files, files in a newer format, and files for another map need attention before Save can write them. Correct the file and read it again, or back it up and make a fresh start. See [recover a protected scene patch file](recover-scene-patch-files.md).

## Choose a scene patch file version

Scene Patcher checks `Data/scene-patches.json` when the game regains focus and when you click **Refresh** or **Save**. It compares content and ignores changes such as spacing, member order, and the order of entries with stable identities.

When the file changes outside the session, the **Version choice** panel replaces the inspector tabs and explains how to continue.

While **Version choice** is open, you can still click **Refresh** or open **Session details**. The unavailable controls give the reason in their tooltips. Scroll the message area to see any messages that don't fit. The native **Save** button remains available, but a save request reports the reason it can't write. If **Scene Patcher** is closed, you see an alert.

Choose which changes to keep.

- **Use file version** applies the changed file in this session. Confirm to discard unsaved scene patch edits. Unsaved native map edits remain.
- **Keep editor version** keeps this session's scene patch edits. The next Save writes the editor version over the changed file.
- **Import** brings the file's changes into the session. See [Import outside changes](#import-outside-changes).

After **Use file version**, the discarded steps keep their original names in native Undo and Redo, but do nothing. Earlier scene patch steps can no longer change the scene patch file through Undo or Redo. Scene Patcher shows **Saved** if the current content equals the file on disk and **Unsaved** if it differs.

After **Use file version**, the message area shows how many modifications were applied. It names each modification that was not applied and gives the reason, such as an attempt to detach construction segments. The modification stays in the file. The **Changes** tab gives the reason, as it does for refusals during world load.

For a refused modification, the outliner shows `×` and the state line shows `× REFUSED`. Look in the game's log for the refusal. **Problems** lists defects of the object itself, so a file refusal alone doesn't put the object there. If you remove a refused modification, native **Undo** puts it back in the file without applying it.

You can resolve the version choice without reloading. The choice stays open after Scene Patcher detects the change. Undo, Redo, and **Remove modification** update what the reload confirmation reports. If the file changed while the game was closed, the next editor load reads it directly.

### Import outside changes

In **Version choice**, click **Import**. The import panel lists each change since Scene Patcher last read or wrote the file, including changes outside the modifications. Each entry is marked **New**, **Changed**, or **Removed** and shows what it affects.

The panel shows the editor and file versions for each conflict.

- Your scene patch edits and the changed file both change the same entry.
- Your edits and the file change one object under different modification IDs.
- Both introduce the same modification ID with different content.

For each conflict, click **Editor version** or **File version**. **File version** discards your edits for that conflict. The discarded Undo and Redo steps keep their names but do nothing.

After you choose a version for each conflict, click **Import** to apply the changes together. Your other scene patch edits keep their values. Check the message area for the result, then click the native **Save** button if you want to write the changes to disk.

To discard the conflict choices and return to **Version choice**, click **Cancel**.

Import adds no native history step. After an import without conflicts, **Undo** reverses your last action before the import. Undo or Redo of an earlier action keeps imported values. If an import change fails, Scene Patcher restores the previous state and reports the reason.

If an import adds a modification that names one of your earlier edits in `dependsOn`, Undo or Redo can't remove that edit. Scene Patcher refuses the step before it changes anything, names the modification that depends on the edit, and leaves the step in its place in the history. To continue, remove that `dependsOn` entry in the file, import the file, and click **Undo** or **Redo** again. If Undo or Redo would remove the mod object that contains the part, remove the part edit itself from the file before you import it again. See [Edit or remove a mod object](duplicating-scene-objects.md#edit-or-remove-a-mod-object).

While **Import** is open, **Save** refuses to write. Complete the import or click **Cancel** first. After import, the scene patch status is **Saved** if its content equals the file on disk and **Unsaved** if it differs. Repair an invalid file before importing it.

### Repair the scene patch file

If Scene Patcher can't read the file or doesn't recognize its format version, the **Repair** panel replaces the inspector tabs. Check the diagnosis and line numbers. Click **Details** for more information, **Copy** to copy it, or **Keep editor version** to use the editor's version. **Use file version** and **Import** require a readable file.

Outside **Repair**, you can still click **Refresh** or open **Session details**. Until you resolve the file issue, **Save** shows the diagnosis and writes nothing. See [recover a protected scene patch file](recover-scene-patch-files.md).

When the file becomes readable again, Scene Patcher shows the version choice if its content changed. If the content is the same, the choice clears.

## Set a numeric placement

For an edit that keeps the same object selected and lets you review changes before **Apply**, see [complete an edit with a guided task](completing-guided-tasks.md).

1. Find the object in the [outliner](inspect-scene-objects.md) or [select it in the world](select-world-targets.md), then confirm its identity.
2. On the **Placement** tab, use **Numeric** mode to enter the values. Use the decimal separator from your computer's regional settings, as in the native map editor. The fields show numbers the same way.
3. Click **Apply**.

The **Position (m)** row shows map coordinates, and **Rotation (deg)** shows rotation in degrees. Each row has **X**, **Y**, and **Z** fields for editable objects. Other objects show two read-only lines, such as `X 4361.091  Y 528.405  Z 5380.431 (m)`. Check the amber **Editing** message for the reason.

The fields show three decimal places without scientific notation. Each field you leave alone keeps its exact value. For example, changing X keeps Y, Z, and rotation.

**Apply** becomes available as soon as a field value differs from the current placement. You can apply without leaving the field or pressing <kbd>Enter</kbd>. If editing is unavailable, check **Supported edits** on the **Object** tab. Applying the placement the object has without this mod clears the placement from the modification.

**Apply** moves the object and updates its entry in the scene patch file. A fixed placement stores the position in meters and the rotation as a quaternion. If only Z changes, for example, the file keeps the original text of X and Y. Changes replace values in the same entry. To refill the fields from the inspected object, click **Read**.

### Check the result and refresh

Before an edit, Scene Patcher checks that the inventory is current and that the object and its placement, activity, bindings, and dependencies still match the inspection.

The first message shows the action and its progress. When the edit completes, Scene Patcher refreshes the inventory shortly after. After native Undo, Redo, or another native edit, click **Refresh** before editing again.

Check the message area for the result or reason the action couldn't run. Newer messages appear above dimmed older ones, and each names its action. A **Gizmo** result keeps the previous **Copy ID** result below it. Only the latest automatic follow-up, such as **Terrain output**, stays visible. Scroll to read messages that don't fit. Inspecting another object clears them.

The line above the messages reports a pending world choice, gizmo, or snap, or explains under **Editing** why you can't edit. Each unavailable action stays visible with the reason in its tooltip. With **Debug logging** on, the Player log also records reasons such as a stale inventory, unreadable values, or a pending selection or gizmo.

## Disable or enable the object

On the **Object** tab, click **Disable** or **Enable**. The same modification stores placement and either `"active": false` or `"active": true`. The game releases culling and the terrain mask for a disabled location sign. A disabled bridge stops colliding.

Generic activity needs patcher 0.2.0. Activity for native location signs, bridges, and track markers needs 0.5.0. Save reads the scene patch file to determine the minimum. See the [scene patch file reference](scene-patch-file-v1.md#dependency-minimum).

After you edit a location sign, check **Terrain** on the **Changes** tab for regeneration at the old and new positions. The game regenerates the terrain separately from Save. See [move a location sign with its terrain effects](moving-location-signs.md) for how to check the result or retry.

## Undo and redo

Each completed edit adds one step to the native map editor's history. Click **Undo** or **Redo** to restore or reapply the object state and the matching scene patch file change. Reloading ends that history.

If native Undo or Redo stops on an error, **Session details** shows **Incomplete operation**. Save can still write the current state. Until you reload, the title star, Save button tint and tooltip, and exit confirmation continue to report unsaved native map data because the history can't confirm what's saved.

If a Scene Patcher edit can't be reversed or reapplied, **Session details** also shows **Incomplete operation**. The file keeps the state shown in the window and the editor still reports unsaved work. You can still save.

## Remove a modification

Click **Remove modification** to clear this mod's change to the selected object. The object returns to its effective underlying state, with the remaining modifications still applied. Click **Undo** to restore the removed modification or **Save** to write the removal.

If another modification lists this one in `dependsOn`, read the refusal for the modifications to change or remove first. The same rule applies to **Clear activity** or any edit that would empty the modification.

The editor preserves modifications with content that this patcher version doesn't understand. It prevents editing or removing them there.

Scene Patcher blocks an entry if its dependency is missing, fails, or forms a cycle. Check the refusal for the reason. You can remove the entry if no other entry names it in `dependsOn`. To fix a cycle, break it in the file and reopen the editor. If a manually written file contains several modifications for one object, combine them in the file first.

## Save

Click the native map editor's **Save** button to write the edited mod's changes.

- The native map data.
- `Data/scene-patches.json`.
- The patcher dependency in `Info.json`.

Save adds or raises `crankyant/scene-patcher >=<minimum>` to the highest minimum required by the scene patch file. Legacy fixed placement needs `0.1.0`, generic activity needs `0.2.0`, and newer capabilities need `0.5.0`. See the [dependency reference](scene-patch-file-v1.md#dependency-minimum). Save keeps a sufficient constraint, including any upper bound. It writes each patcher file only if its content changes and keeps the editor open.

The title star, orange Save button, and **Unsaved Changes** tooltip cover all three writes. They appear when an edit, Undo, or Redo leaves a state different from the last complete Save, even if only the scene patch file changed or the new history contains the same number of steps. **Save** is always enabled. If there's no unsaved work, it writes no patcher file.

## Retry after a failed Save

If Save is refused, check **Scene Patcher** for the reason. For example, you might need to choose a file version first. With the window closed, an alert gives the reason.

If a write fails, the editor shows **Save Failed** with the cause and the completed and outstanding writes. **Session details** repeats this under **Last Save failed**. Completed writes stay on disk. Outstanding changes stay in memory and the editor reports unsaved work.

Scene Patcher writes the new `Data/scene-patches.json` or `Info.json` to a neighboring `.saving` file, then replaces the original. If the write stops midway, it leaves the previous file intact, or leaves no original on a first Save. It removes the unfinished `.saving` file. If an interruption such as a crash leaves that file behind, the next Save replaces it.

If another program keeps a file open briefly, Save retries for up to half a second before it reports a failure.

Fix the cause, such as a locked or read-only file, and click **Save** again. The retry writes only what remains. If `Data/scene-patches.json` changed outside the session, click **Use file version**, **Keep editor version**, or **Import** before retrying. Back up a file that needs repair before replacing it.

If the existing constraint in `Info.json`, such as `^0.1.0`, excludes the required patcher version, correct the constraint and save again.

## Retry after a failed edit

Check the message area before you retry.

- If Scene Patcher refused the edit, it kept the scene, file, and history as they were. Correct the value or selection in the message. If the object or inventory changed, click **Refresh**, inspect the object again, and retry.
- If the edit failed and Scene Patcher restored the object, the file and history stayed as they were. Correct the cause and retry. For a restored location sign, the game may still be rebuilding terrain. Wait for that to finish or click **Retry** on **Changes** to request it again.
- If cleanup is incomplete, Scene Patcher couldn't verify what it restored. The message and footer show what remains or what it couldn't check, such as a different position or a detection span that is still registered. Resolve the cleanup before editing that object. Other objects remain editable and earlier edits stay in place.

Click **Guide** to open instructions for the failed operation.

### Resolve an incomplete cleanup

Click **Recheck** to compare the object with the scene patch file and apply the file's state where they differ. For example, it removes a detection addition left behind by a failed edit and keeps an addition already named in the file. It checks the modifications before making changes, as it does on world load. If it refuses a modification, such as a crossing addition with an invalid source, check the reason. The edit stays blocked. Reload the editor and correct or remove the refused modification.

You can edit again once the object and file agree. If **Recheck** still reports differences, reload the editor. **Refresh** reads the scene and leaves the block in place.

To retry a failed edit, correct it or click **Recheck**. Scene Patcher checks the object and its requirements before changing anything.

## Leave the native map editor

If unsaved work remains, the exit confirmation names the data that would be discarded. Click **Cancel** to return to the editor or **Exit** to discard it. The confirmation appears when you leave in any of these ways:

- Click the editor's close button or close the editor menu.
- Click **Quit** in the pause menu.
- Accept an invitation to another railroad. Scene Patcher asks before the game's own join question.
- Load a save through the game's saves service. The game reports the request as busy, and the save loads only after you click **Exit**.

While the confirmation is open, other ways out do nothing, and the saves service reports further loads as busy. **Exit** continues only the request that opened the confirmation.

If the game returns to the main menu on its own, after an error or a lost connection, it doesn't ask.

For the fields written by Save, see [scene patch file v1](scene-patch-file-v1.md).

## Reload the native map editor

In **Scene Patcher**, click **Reload Map Editor...**. The confirmation warns that reloading ends native Undo/Redo history.

- **Cancel** keeps the native map editor and your work open.
- **Save and Reload** writes the native and Scene Patcher changes, then reloads after the writes succeed.
- **Discard and Reload** discards unsaved work. Anything written during a partial Save stays on disk.
- **Reload** appears when all work is saved.

If Save fails, the native map editor stays open and reports the completed and outstanding writes. The game saves terrain per tile, so the report can name how many terrain tiles were written and how many are still to save. If Scene Patcher can't tell whether part of the terrain data was written, the report says so.

If the file needs a version choice or repair, choose between discarding unsaved work and canceling. To save during **Version choice**, first click **Use file version** or **Keep editor version**. During **Repair**, first correct the file outside Scene Patcher, or click **Keep editor version**. If you keep the editor version, the backup must also succeed.

If Undo or Redo stopped because of an error, **Save and Reload** isn't available. Click **Cancel** and save your changes. After that Save, the confirmation still lists the map data as unsaved, because Scene Patcher can't check the Undo history. Then open the confirmation again and click **Discard and Reload**.

Reload opens the requested map definition. For the same map, Scene Patcher records the camera's ground location in map coordinates, its distance, and both angles. It returns to that view when the editor and camera are ready. From a fly or first-person camera, it returns to the location only. The request survives mod replacement in the same process, expires after five minutes, and clears if you open another map. If you move the camera while the map is still loading around it, the camera stays where you moved it. Select your object again after reloading. The native Undo/Redo history starts over.

Restart Railroader after installing or replacing a DLL.
