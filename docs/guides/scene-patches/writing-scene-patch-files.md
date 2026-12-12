<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Write a scene patch file

Use a text editor to create or correct `Data/scene-patches.json`, the file Scene Patcher reads and writes. Keep one scene patch file in the supplying mod. Test with a separate copy of the mod and a disposable save.

## Create the file

1. Open the map in the native map editor. Inspect each object in **Scene Patcher**, then click **Copy ID** for the scene target map and exact target members. Keep any key the editor supplies for a shared path, such as `padMarkerId` for a crossbuck, or `markerId` or `mapPosition` for another object. See [inspect scene objects](inspect-scene-objects.md).
2. Back up the existing file before you edit it. For a new file, start with the [complete v1 example](scene-patch-file-v1.md#minimal-example). Save it as strict UTF-8 JSON. Set `sourceMap.mapId` to the scene target map. Maps that inherit it also receive the scene patch. If the edited mod has a map patch, use one of its map layers, such as the bottom map layer.
3. Give each entry in `modifications` a unique key. Set `target` from **Copy ID** and add only the values you want to change. List prerequisite modification IDs from the same file in `dependsOn`, or use `[]` if there are none. See the [v1 reference](scene-patch-file-v1.md#modification-fields) for placement, activity, and when you can detach a relationship.
4. Check the [dependency minimum](scene-patch-file-v1.md#dependency-minimum) for each modification. In `Info.json`, include `crankyant/scene-patcher >=<minimum>` in `dependencies.required`, with a version sufficient for the whole file. Keep any stricter compatible constraint.

For a placement example, see [Write fixed scene placement](writing-fixed-placement.md). Before editing a crossing, check its circuit, source, and controller prerequisites in the [operation guides in the manual](modder-manual.md#choose-an-operation).

## Validate the result

1. In the JSON, check the format version and target identities. Check for duplicate property names, missing dependency IDs, and cycles. When editing one setting, keep unrelated members and modifications even if you don't recognize them.
2. Open the edited mod in the native map editor. For each target, check the **Changes** tab. If you changed the file during an open session, [choose a scene patch file version](editing-placement-in-the-map-editor.md#choose-a-scene-patch-file-version). Review which modifications applied and which the patcher refused before you click native **Save**.
3. Load the scene target map with the test copy of your mod and the patcher enabled. Check the change and what depends on it. For example, look at the rebuilt pad or test crossing detection or collision. If a change didn't apply, check the game's warnings. Verify that unrelated objects and relationships still work.

## Correct a problem

- For a missing or ambiguous target, find the intended object again. Replace the `target` with the target members from **Copy ID**. Check that the scene target map is in the loaded map context.
- If a modification fails, read the reason and correct the target, value, or prerequisite it names. Any modification that depends on it must wait for it to succeed. Test the file on the next world load.
- If the patcher protects the file from overwrite, follow [recover a protected scene patch file](recover-scene-patch-files.md). Click **Read again** when available. Keep the backup until you've checked the corrected file. Use a compatible patcher to edit content in a newer format.
