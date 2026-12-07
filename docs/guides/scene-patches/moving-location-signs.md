<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Move a location sign with its terrain effects

Move, rotate, disable, or restore a location sign and its scene ground mask. The game regenerates the affected terrain from the mask. For saving and undoing edits, see [edit placement in the native map editor](editing-placement-in-the-map-editor.md). For JSON fields, see [scene patch file v1](scene-patch-file-v1.md).

## Check that the object is a location sign

The patcher looks for a `Helpers.Culling.RendererCuller` and exactly one `Map.Runtime.MaskComponents.CircleMapMask` on the sign itself. The culler controls visibility by distance. The mask keeps generated trees and other terrain output away from the sign. A sign has no logical binding to track.

In the native map editor, open **Scene Patcher**, click **Refresh**, and select the sign in the outliner. On the **Object** tab, **Identity** shows the structure `location-sign-v1`. Under **Supported edits**, check whether you can **Move**, **Rotate**, **Follow a track**, or **Disable**. The tab gives the reason when an edit is unavailable.

The patcher requires an enabled culler, an enabled mask, and active parent objects. The sign itself may be disabled. The patcher refuses a sign with a `Track.*` component, another culler, another mask component, or another culling handler in its hierarchy.

A mask that flattens the ground moves with the sign. The game restores the ground height where the sign stood and flattens the ground at its new position. **Undo**, **Remove modification**, and restoration after a failed edit also trigger a terrain rebuild at both positions.

## Move or rotate the location sign

1. Inspect the location sign in **Scene Patcher**.
2. On the **Placement** tab, in **Numeric** mode, enter the position in map coordinates and the rotation in degrees.
3. Click **Apply** at the bottom of the tab.

The patcher moves the sign, updates its culling position, and rebuilds the circle mask. It checks the culling sphere and each mask registration at the new position. If the check fails, the patcher attempts to restore the previous state.

The game then rebuilds the terrain. Trees return where the sign stood and disappear where it now stands. On the **Changes** tab, the **Terrain** section shows `Terrain pending:` while the game rebuilds the loaded tiles. Once the terrain work finishes, the section shows `Terrain updated:` and lists the completed positions.

While you inspect the sign, the message area also shows its status under **Terrain output**. The patcher counts a tile that hasn't been built as updated because there's nothing to rebuild yet. The game uses the sign's current mask when it builds the tile.

## Disable or enable the location sign

Click **Disable** at the bottom of the **Object** tab. The game removes the culler and mask registrations and regenerates the terrain without the mask. You can move the sign while it's disabled. Click **Enable** to register the culler and mask at the sign's current position.

The patcher applies `"active": false` on each load and keeps the sign off if the game tries to switch it on.

## Undo, Redo, and removal

Use the native map editor's **Undo** and **Redo** to restore the earlier or later placement, activity, and registrations. The terrain regenerates again. To remove the whole modification, click **Remove modification**. The sign returns to its effective underlying state, with the other modifications in your file still applied. These operations leave no extra culling sphere or mask registration.

## Save and reload

Use native **Save** to write the sign's placement and activity to `Data/scene-patches.json`. The same Save writes the native map data and updates the patcher dependency. On reload, the game regenerates the terrain from the saved sign position. It keeps one set of registrations. If you also use the native terrain tools, the game saves those tile edits separately.

A location sign target requires patcher 0.5.0 or later, except the legacy Sylva location sign. The patcher checks the same pattern for that sign without raising the pattern-based minimum. See the [dependency minimum](scene-patch-file-v1.md#dependency-minimum).

## When the terrain output does not complete

If the game hasn't rebuilt an affected position within 30 seconds, the **Terrain** section shows `Terrain update stopped:` and lists the completed and outstanding positions. You can still save the edit.

1. Make sure the area is loaded. Move the camera back to the sign if needed.
2. On the **Changes** tab, click **Retry**. The outstanding positions stay on the list until the game finishes rebuilding them.
3. If the terrain still doesn't update, save your work and reload the native map editor. The game rebuilds the terrain from the saved position.

In play, the game's **Log** names the sign and lists the completed and outstanding positions. The warning ends with `Report this to the Scene Patcher author.` Reload the map to regenerate the terrain at the position the sign kept.

## When an edit fails

After a failed edit, the patcher attempts to restore the previous placement, activity, culling sphere, and mask registration. Wait for the restored terrain to finish regenerating before you edit the sign again.

If the patcher can't verify restoration or the terrain output stops, click **Recheck**. The patcher reapplies the scene patch file's state if needed and retries any stopped terrain work. Wait for that work to finish before editing again. Reloading the native map editor also clears the block.

## Limits

In Railroader 0.6.2 build 26335745, moving the Sylva sign's circle mask onto a generated tree removed the tree from the generated tile output. Moving the mask back restored that tree. Automated tests use a controlled model of culling, masks, and terrain. This guide has no recorded in-game run of the current terrain update behavior. The patcher reports `Capability.Unchecked` on every build. Other signs qualify through the same component checks, without individual test runs. The research did not establish rendered pixels, GPU tree buffers, height effects, or effects on other vegetation configurations.
