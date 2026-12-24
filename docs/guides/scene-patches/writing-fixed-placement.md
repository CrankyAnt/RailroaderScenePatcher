<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Write fixed scene placement

This example sets fixed placement for the Sylva location sign at `World/Signs/Loc: Sylva Int` in the `BushnellWhittier-MapManager` scene. The sign has structure `location-sign-v1`, a `Helpers.Culling.RendererCuller`, one circle map mask, and no logical binding to track.

An isolated test on Railroader 0.6.2 build 26335745 checked the sign's placement, visible rendering, culler membership, and mask position after a measured origin shift at sampled camera distances. See [move a location sign with its terrain effects](moving-location-signs.md) for what the patcher checks and how it updates terrain. For the general workflow, see [write a scene patch file](writing-scene-patch-files.md).

## Add the scene patch file

Create `Data/scene-patches.json` in the mod that contains the map definition. Use one file for both the editor and play. Fixed placement requires patcher 0.1.0 or later. A location sign that uses the component pattern requires 0.5.0, except the legacy Sylva sign. The patcher checks the same pattern for that sign without raising the pattern-based minimum.

You can also edit the sign in the native map editor. Native **Save** writes both the file and dependency. See [edit and save fixed placement in the native map editor](editing-placement-in-the-map-editor.md). When a world loads in play, the patcher reads the loaded mods in order. In the native map editor, it reads the scene patch files of the edited mod and of the mods that own your map's layers.

Save the file as strict UTF-8 JSON. For `mapId`, use the selected map definition or one of its resolved map layers, usually the bottom map layer. If the edited mod's definition is a map patch, use one of its map layers. **Copy ID** uses the scene target map from the existing file or the bottom map layer for a new file. See [scene patch file fields](scene-patch-file-v1.md#scene-patch-file-fields).

## Describe a fixed placement

In the native map editor, open **Scene Patcher** and click **Refresh**. Select the location sign in the outliner, check its identity and dependencies on the **Object** tab, and click **Copy ID**. Use **Focus** to move the camera to the inspected sign. **Refresh** updates the inventory. See [scene inspection](inspect-scene-objects.md) for stale observations, dependency limits, and inspection-only objects.

Add an entry to `modifications` for each placement, using a unique, non-empty key as its modification ID. This example uses the base-game map (`rr/bushnell-whittier`). Set `sourceMap.mapId` to the loaded map or one of its layers and enter coordinates for your map. The patcher skips the file if the map ID is outside the loaded map context.

```json
{
  "formatVersion": 1,
  "sourceMap": {
    "mapId": "rr/bushnell-whittier"
  },
  "modifications": {
    "move-example-object": {
      "target": {
        "scene": "BushnellWhittier-MapManager",
        "path": "World/Signs/Loc: Sylva Int",
        "component": "Helpers.Culling.RendererCuller",
        "structure": "location-sign-v1"
      },
      "placement": {
        "mode": "fixed",
        "position": [12.0, 2.0, 3.0],
        "rotation": [0.0, 0.0, 0.0, 1.0]
      },
      "dependsOn": []
    }
  }
}
```

Use an identity that matches one location sign in the map context. The sign must match the supported pattern. Write the position as three finite numbers in map coordinates. Write the rotation as a unit quaternion with four finite numbers. The patcher converts the map coordinates to world coordinates, moves the sign, updates the culling position, and rebuilds the circle map mask.

Use the key as the modification ID. A modification has no `id` member, and key order doesn't matter. List prerequisites by modification ID in `dependsOn`, or use an empty array if there are none. A missing, failed, or cyclic dependency blocks the modification that needs it.

## Distribute for multiplayer

Install your mod and Railroader Scene Patcher on the host and every client. Enable Railroader's DLL mod permission on each computer. Railroader uses required mods and their versions to decide who can join. Scene Patcher leaves that check to the game and reads each scene patch file locally.

The host and each client check the map context, target identity, and prerequisites as they load their worlds. A failure appears only in the affected player's game. Players can stay connected, and their changes stay applied. Map coordinates place the sign at the same map position on every computer even if their local world origins differ.

On another load, the patcher uses the stored map position again. If the game rebuilds an object, the patcher removes anything it built for the old object and applies the modification to the new one. Loading the same single-player save again rebuilt the objects and applied each modification once. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer) for repeat loads, failures, and limits of multiplayer testing.

## Check the support boundary

The location sign needs active parents, an enabled culler, and an enabled circle map mask. You can disable the sign itself with `active`. Its hierarchy must have no `Track.*` components or extra culling or mask components. The patcher checks for the game functions it needs to convert coordinates and update culling, masks, and terrain.

See [move or disable a bridge with its collision](placing-bridges.md) for the bridge or [current native targets](scene-patch-file-v1.md#current-native-targets) for the full list of families. The runtime reports `Capability.Unchecked` even when the prerequisites are available. The location sign test covers one sign and build. The full culling range still needs testing.

After a modification fails in play, correct the file or the target and reload the map. The patcher attempts the modification once per load. For field requirements, see [scene patch file v1](scene-patch-file-v1.md).
