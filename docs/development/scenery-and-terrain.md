<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Scenery and terrain

Railroader and Unity behavior that the culling, placement, terrain mask, and mod object code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`.

## Culling and placement

- `SimpleCuller.Update` doesn't run while its object is culled, so a move doesn't reach the culling sphere. Notify it directly (`Families/GroupWorld.cs:641`).
- `RendererCuller` builds its renderer list on its first wake. Wait for it to start (`Core/Editing/PartCulling.cs:503`).
- Railroader destroys the culling managers on `MapWillUnloadEvent`, and touching them afterwards recreates them during the unload (`World/PartCullingHost.cs:23`, `:85`).
- Enabling a board registers its culling sphere and `CircleMapMask` modifiers at its placement. After a transform-only move, notify the culler and rebuild the mask (`Families/LocationSignFamily.cs:77`).
- A statically batched renderer's `MeshFilter.sharedMesh` is the whole combined mesh, so it gives no part bounds (`World/RendererBoxes.cs:209`).
- `PropInstance` loads its model only near the camera, and the game's flags in that model don't mark it transient. Group frames treat the model as part of the prop (`Families/GroupPlacement.cs:82`).
- `BulkScenery.Rebuild` builds a new collider mesh and doesn't destroy the old one. Destroy the replaced mesh after the rebuild (`Families/GroupWorld.cs:656`).
- A milepost's text mesh appears on its first activation. The model comparison leaves text meshes out (`Families/MilepostFamily.cs:99`).

## Terrain masks

- A mask's axis has no direction. Compare axes by absolute angle (`Core/Editing/GroundMasks.cs:93`).
- In Railroader 0.6.3, `MapMaskBase.ApplyModifiers` counts the heightmap plus each valid Biome and MaskName target. The patcher repeats that count (`Families/GroundMaskWorld.cs:72`).
- `RectangleMapMask` runs its axis along its longer side (`Families/GroundMaskWorld.cs:83`).
- Terrain-hit positions vary by about 2.9 mm in single precision, so distances within 1 cm count as a tie (`Core/Editing/ModObjects.cs:92`).

## Mod object copies

- Instantiating under an inactive parent keeps `Awake` and `OnEnable` from running. Copies are built under an inactive holder (`World/ModObjectWorld.cs:176`).
- The game's teleport reads `GameObject.name`, so a renamed copy keeps its path name apart (`World/ModObjectWorld.cs:54`).
- A copied grade crossing keeps the source's circuits, spans, whistle signs, bell player, and pad meshes, which drive the source's graph and bell state. Strip them (`World/ModObjectWorld.cs:363`).
- `RendererCuller` captures the enabled renderers on start, and an ancestor's culler can hide a child. A copy enables what source cullers hid (`World/ModObjectWorld.cs:394`, `:409`).
- `NightLightController` records its starting intensity as full brightness. A copy made at night starts at the source's full intensity (`World/ModObjectWorld.cs:416`).
- A parent `WorldTransformerTarget` already shifts its children, so copied targets go (`World/ModObjectWorld.cs:426`).
- `PropInstance` loads its own model on start, so the copied model goes (`World/ModObjectWorld.cs:427`).
- `Destroy` waits for the end of the frame. Disable and reparent a removed copy first to free its registrations and scene path at once (`World/ModObjectWorld.cs:491`).
